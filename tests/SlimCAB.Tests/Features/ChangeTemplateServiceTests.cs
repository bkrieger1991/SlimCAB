using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Infrastructure.Persistence;

namespace SlimCAB.Tests.Features;

public class ChangeTemplateServiceTests
{
    [Fact]
    public void CalculateUpcomingOccurrences_HandlesWeeklyBiWeeklyAndMonthly()
    {
        var anchor = new DateTime(2026, 12, 3, 0, 0, 0, DateTimeKind.Utc); // Thursday
        var template = new ChangeTemplate
        {
            RecurrencePattern = RecurrencePattern.BiWeekly,
            DayOfWeek = DayOfWeek.Thursday,
            StartHourUtc = 17,
            StartMinuteUtc = 0,
            AnchorDateUtc = anchor
        };

        var biWeekly = ChangeTemplateService.CalculateUpcomingOccurrences(template, anchor, horizonDays: 30);
        Assert.Equal(3, biWeekly.Count);
        Assert.Equal(new DateTime(2026, 12, 3, 17, 0, 0, DateTimeKind.Utc), biWeekly[0]);
        Assert.Equal(new DateTime(2026, 12, 17, 17, 0, 0, DateTimeKind.Utc), biWeekly[1]);
        Assert.Equal(new DateTime(2026, 12, 31, 17, 0, 0, DateTimeKind.Utc), biWeekly[2]);

        template.RecurrencePattern = RecurrencePattern.Monthly;
        var monthly = ChangeTemplateService.CalculateUpcomingOccurrences(template, anchor, horizonDays: 45);
        Assert.Contains(new DateTime(2026, 12, 3, 17, 0, 0, DateTimeKind.Utc), monthly);
        Assert.Contains(new DateTime(2027, 1, 7, 17, 0, 0, DateTimeKind.Utc), monthly);
    }

    [Fact]
    public async Task GenerateAndSkip_AreIdempotentAndExcludeSkippedDates()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        var now = new DateTime(2026, 12, 14, 8, 0, 0, DateTimeKind.Utc);
        var team = new Team { Id = Guid.NewGuid(), Name = "WMS", ShortCode = "WMS" };
        var user = new AppUser { Id = Guid.NewGuid(), Username = "wms", DisplayName = "WMS Lead", TeamId = team.Id };
        var sys = new ManagedSystem { Id = Guid.NewGuid(), Name = "WMS", Code = "WMS", OwnerTeamId = team.Id };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.Add(team);
            db.AppUsers.Add(user);
            db.ManagedSystems.Add(sys);
            await db.SaveChangesAsync();
        }

        var clock = new FixedClock(now);
        var service = new ChangeTemplateService(new TestFactory(options), new AuditWriter(clock), clock);
        var actor = new CurrentUserInfo(user.Id, user.Username, user.DisplayName, "", UserRole.TeamMember, team.Id, team.Name);

        var created = await service.CreateAsync(new CreateChangeTemplateRequest(
            "WMS Weekly", team.Id, [sys.Id], ChangeCategory.Standard,
            ImpactLevel.None, 0, RiskLevel.Low, "WMS Routine", "Weekly release", "",
            RecurrencePattern.Weekly, DayOfWeek.Thursday, 17, 0, 30), actor);
        Assert.True(created.Success);
        var tplId = created.TemplateId!.Value;

        var firstCount = await service.GenerateUpcomingDraftsAsync(tplId, actor, horizonDays: 14);
        var secondCount = await service.GenerateUpcomingDraftsAsync(tplId, actor, horizonDays: 14);

        Assert.Equal(2, firstCount);
        Assert.Equal(0, secondCount);

        var skipped = await service.SkipNextOccurrenceAsync(tplId, actor);
        Assert.NotNull(skipped);

        await using var verifyDb = new SqliteAppDbContext(options);
        var canceledCount = await verifyDb.ChangeRequests.CountAsync(c => c.TemplateId == tplId && c.Status == ChangeStatus.Canceled);
        Assert.Equal(1, canceledCount);
    }

    [Fact]
    public async Task UpdateAsync_UpdatesSeriesAndReconcilesAffectedSystems()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        var now = new DateTime(2026, 12, 14, 8, 0, 0, DateTimeKind.Utc);
        var team1 = new Team { Id = Guid.NewGuid(), Name = "WMS", ShortCode = "WMS" };
        var team2 = new Team { Id = Guid.NewGuid(), Name = "ERP", ShortCode = "ERP" };
        var user = new AppUser { Id = Guid.NewGuid(), Username = "wms", DisplayName = "WMS Lead", TeamId = team1.Id };
        var sys1 = new ManagedSystem { Id = Guid.NewGuid(), Name = "WMS Core", Code = "WMS", OwnerTeamId = team1.Id };
        var sys2 = new ManagedSystem { Id = Guid.NewGuid(), Name = "WMS Scanner", Code = "SCAN", OwnerTeamId = team1.Id };
        var sys3 = new ManagedSystem { Id = Guid.NewGuid(), Name = "ERP Sync", Code = "ERP", OwnerTeamId = team2.Id };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.AddRange(team1, team2);
            db.AppUsers.Add(user);
            db.ManagedSystems.AddRange(sys1, sys2, sys3);
            await db.SaveChangesAsync();
        }

        var clock = new FixedClock(now);
        var service = new ChangeTemplateService(new TestFactory(options), new AuditWriter(clock), clock);
        var actor = new CurrentUserInfo(user.Id, user.Username, user.DisplayName, "", UserRole.Moderator, team1.Id, team1.Name);

        var created = await service.CreateAsync(new CreateChangeTemplateRequest(
            "WMS Weekly", team1.Id, [sys1.Id, sys2.Id], ChangeCategory.Standard,
            ImpactLevel.None, 0, RiskLevel.Low, "WMS Routine", "Weekly release", "",
            RecurrencePattern.Weekly, DayOfWeek.Thursday, 17, 0, 30), actor);
        Assert.True(created.Success);
        var tplId = created.TemplateId!.Value;

        var (success, error) = await service.UpdateAsync(new UpdateChangeTemplateRequest(
            tplId, "WMS & ERP Train", team2.Id, [sys2.Id, sys3.Id], ChangeCategory.Normal,
            ImpactLevel.BriefInterruption, 15, RiskLevel.Medium, "Combined Release", "Updated summary", "Rollback via tag",
            RecurrencePattern.BiWeekly, DayOfWeek.Friday, 18, 30, 45), actor);

        Assert.True(success);
        Assert.Null(error);

        var updated = await service.GetByIdAsync(tplId);
        Assert.NotNull(updated);
        Assert.Equal("WMS & ERP Train", updated!.Name);
        Assert.Equal(team2.Id, updated.TeamId);
        Assert.Equal(ChangeCategory.Normal, updated.DefaultCategory);
        Assert.Equal(ImpactLevel.BriefInterruption, updated.DefaultImpactLevel);
        Assert.Equal(15, updated.DefaultDowntimeMinutes);
        Assert.Equal(RiskLevel.Medium, updated.DefaultRiskLevel);
        Assert.Equal("Combined Release", updated.DefaultTitle);
        Assert.Equal("Updated summary", updated.DefaultSummary);
        Assert.Equal("Rollback via tag", updated.DefaultRollbackNotes);
        Assert.Equal(RecurrencePattern.BiWeekly, updated.RecurrencePattern);
        Assert.Equal(DayOfWeek.Friday, updated.DayOfWeek);
        Assert.Equal(18, updated.StartHourUtc);
        Assert.Equal(30, updated.StartMinuteUtc);
        Assert.Equal(45, updated.DurationMinutes);
        Assert.Equal(["ERP", "SCAN"], updated.AffectedSystems.Select(s => s.Code).ToList());

        await using var verifyDb = new SqliteAppDbContext(options);
        var auditExists = await verifyDb.AuditEvents.AnyAsync(a => a.EntityId == tplId && a.EventType == AuditEventType.Updated);
        Assert.True(auditExists);
    }

    [Fact]
    public async Task UpdateAsync_ValidatesRequiredFieldsAndMissingSeries()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
        }

        var clock = new FixedClock(new DateTime(2026, 12, 14, 8, 0, 0, DateTimeKind.Utc));
        var service = new ChangeTemplateService(new TestFactory(options), new AuditWriter(clock), clock);
        var actor = new CurrentUserInfo(Guid.NewGuid(), "tester", "Tester", "", UserRole.TeamMember, null, "");

        var missing = await service.UpdateAsync(new UpdateChangeTemplateRequest(
            Guid.NewGuid(), "Valid", Guid.NewGuid(), [Guid.NewGuid()], ChangeCategory.Standard,
            ImpactLevel.None, 0, RiskLevel.Low, "Title", "", "",
            RecurrencePattern.Weekly, DayOfWeek.Monday, 10, 0, 30), actor);
        Assert.False(missing.Success);
        Assert.Equal("Recurring series not found.", missing.Error);

        var blankName = await service.UpdateAsync(new UpdateChangeTemplateRequest(
            Guid.NewGuid(), " ", Guid.NewGuid(), [Guid.NewGuid()], ChangeCategory.Standard,
            ImpactLevel.None, 0, RiskLevel.Low, "Title", "", "",
            RecurrencePattern.Weekly, DayOfWeek.Monday, 10, 0, 30), actor);
        Assert.False(blankName.Success);
        Assert.Equal("Series name is required.", blankName.Error);

        var blankTitle = await service.UpdateAsync(new UpdateChangeTemplateRequest(
            Guid.NewGuid(), "Name", Guid.NewGuid(), [Guid.NewGuid()], ChangeCategory.Standard,
            ImpactLevel.None, 0, RiskLevel.Low, " ", "", "",
            RecurrencePattern.Weekly, DayOfWeek.Monday, 10, 0, 30), actor);
        Assert.False(blankTitle.Success);
        Assert.Equal("Default change title is required.", blankTitle.Error);

        var noSystems = await service.UpdateAsync(new UpdateChangeTemplateRequest(
            Guid.NewGuid(), "Name", Guid.NewGuid(), [], ChangeCategory.Standard,
            ImpactLevel.None, 0, RiskLevel.Low, "Title", "", "",
            RecurrencePattern.Weekly, DayOfWeek.Monday, 10, 0, 30), actor);
        Assert.False(noSystems.Success);
        Assert.Equal("Select at least one affected system.", noSystems.Error);
    }

    [Fact]
    public async Task TeamOwnership_BlocksTeamMemberFromManagingOtherTeamsSeries()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        var now = new DateTime(2026, 12, 14, 8, 0, 0, DateTimeKind.Utc);
        var teamA = new Team { Id = Guid.NewGuid(), Name = "WMS", ShortCode = "WMS" };
        var teamB = new Team { Id = Guid.NewGuid(), Name = "ERP", ShortCode = "ERP" };
        var userA = new AppUser { Id = Guid.NewGuid(), Username = "wms", DisplayName = "WMS Dev", TeamId = teamA.Id };
        var userB = new AppUser { Id = Guid.NewGuid(), Username = "erp", DisplayName = "ERP Dev", TeamId = teamB.Id };
        var mod = new AppUser { Id = Guid.NewGuid(), Username = "mod", DisplayName = "CAB Mod", TeamId = teamA.Id, Role = UserRole.Moderator };
        var sysB = new ManagedSystem { Id = Guid.NewGuid(), Name = "ERP Core", Code = "ERP", OwnerTeamId = teamB.Id };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.AddRange(teamA, teamB);
            db.AppUsers.AddRange(userA, userB, mod);
            db.ManagedSystems.Add(sysB);
            await db.SaveChangesAsync();
        }

        var clock = new FixedClock(now);
        var service = new ChangeTemplateService(new TestFactory(options), new AuditWriter(clock), clock);
        var actorA = new CurrentUserInfo(userA.Id, userA.Username, userA.DisplayName, "", UserRole.TeamMember, teamA.Id, teamA.Name);
        var actorB = new CurrentUserInfo(userB.Id, userB.Username, userB.DisplayName, "", UserRole.TeamMember, teamB.Id, teamB.Name);
        var actorMod = new CurrentUserInfo(mod.Id, mod.Username, mod.DisplayName, "", UserRole.Moderator, teamA.Id, teamA.Name);

        var forbiddenCreate = await service.CreateAsync(new CreateChangeTemplateRequest(
            "ERP Weekly", teamB.Id, [sysB.Id], ChangeCategory.Standard,
            ImpactLevel.None, 0, RiskLevel.Low, "ERP Routine", "", "",
            RecurrencePattern.Weekly, DayOfWeek.Thursday, 17, 0, 30), actorA);
        Assert.False(forbiddenCreate.Success);

        var createdB = await service.CreateAsync(new CreateChangeTemplateRequest(
            "ERP Weekly", teamB.Id, [sysB.Id], ChangeCategory.Standard,
            ImpactLevel.None, 0, RiskLevel.Low, "ERP Routine", "", "",
            RecurrencePattern.Weekly, DayOfWeek.Thursday, 17, 0, 30), actorB);
        Assert.True(createdB.Success);
        var tplBId = createdB.TemplateId!.Value;

        var forbiddenUpdate = await service.UpdateAsync(new UpdateChangeTemplateRequest(
            tplBId, "Hijack", teamB.Id, [sysB.Id], ChangeCategory.Standard,
            ImpactLevel.None, 0, RiskLevel.Low, "Hijack", "", "",
            RecurrencePattern.Weekly, DayOfWeek.Friday, 18, 0, 30), actorA);
        Assert.False(forbiddenUpdate.Success);

        Assert.Equal(0, await service.GenerateUpcomingDraftsAsync(tplBId, actorA, 14));
        Assert.Null(await service.SkipNextOccurrenceAsync(tplBId, actorA));

        var forbiddenArchive = await service.ArchiveAsync(tplBId, actorA);
        Assert.False(forbiddenArchive.Success);

        var modUpdate = await service.UpdateAsync(new UpdateChangeTemplateRequest(
            tplBId, "ERP BiWeekly", teamB.Id, [sysB.Id], ChangeCategory.Standard,
            ImpactLevel.None, 0, RiskLevel.Low, "ERP Routine", "Maint", "",
            RecurrencePattern.BiWeekly, DayOfWeek.Friday, 18, 0, 30), actorMod);
        Assert.True(modUpdate.Success);

        var modArchive = await service.ArchiveAsync(tplBId, actorMod);
        Assert.True(modArchive.Success);
    }

    private sealed class TestFactory(DbContextOptions<SqliteAppDbContext> options) : IAppDbContextFactory
    {
        public Task<IAppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IAppDbContext>(new SqliteAppDbContext(options));
    }

    private sealed class FixedClock(DateTime utcNow) : IDateTimeProvider
    {
        public DateTime UtcNow { get; } = utcNow;
    }
}

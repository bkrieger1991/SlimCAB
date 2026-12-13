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

        var tplId = await service.CreateAsync(new CreateChangeTemplateRequest(
            "WMS Weekly", team.Id, [sys.Id], ChangeCategory.Standard,
            ImpactLevel.None, 0, RiskLevel.Low, "WMS Routine", "Weekly release", "",
            RecurrencePattern.Weekly, DayOfWeek.Thursday, 17, 0, 30));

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

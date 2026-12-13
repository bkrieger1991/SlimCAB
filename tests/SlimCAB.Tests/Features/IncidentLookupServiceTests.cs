using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.IncidentLookup;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;
using SlimCAB.Infrastructure.Persistence;

namespace SlimCAB.Tests.Features;

public class IncidentLookupServiceTests
{
    [Fact]
    public async Task SearchAsync_SeparatesDirectAndRelatedChanges_AndFlagWritesAuditEvent()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<SqliteAppDbContext>()
            .UseSqlite(connection)
            .Options;

        await using (var setupDb = new SqliteAppDbContext(options))
        {
            await setupDb.Database.EnsureCreatedAsync();
        }

        var factory = new InMemorySqliteFactory(options);
        var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        var clock = new FixedClock(now);

        var team = new Team { Id = Guid.NewGuid(), Name = "Core", ShortCode = "CORE" };
        var user = new AppUser { Id = Guid.NewGuid(), Username = "alice", DisplayName = "Alice", Role = UserRole.Moderator, TeamId = team.Id };
        var mes = new ManagedSystem { Id = Guid.NewGuid(), Name = "MES", Code = "MES", OwnerTeamId = team.Id };
        var erp = new ManagedSystem { Id = Guid.NewGuid(), Name = "ERP", Code = "ERP", OwnerTeamId = team.Id };

        var directChange = new ChangeRequest
        {
            Id = Guid.NewGuid(),
            Title = "MES Printer Driver Update",
            Summary = "Updated spooler",
            SubmittingTeamId = team.Id,
            PrimarySystemId = mes.Id,
            Status = ChangeStatus.Completed,
            PlannedStartUtc = now.AddHours(-5),
            PlannedEndUtc = now.AddHours(-4),
            ActualCompletedAtUtc = now.AddHours(-4),
            CreatedByUserId = user.Id,
            CreatedAtUtc = now.AddHours(-6),
            UpdatedAtUtc = now.AddHours(-4)
        };

        var upstreamChange = new ChangeRequest
        {
            Id = Guid.NewGuid(),
            Title = "ERP API Timeout Tuning",
            Summary = "Changed connection pool",
            SubmittingTeamId = team.Id,
            PrimarySystemId = erp.Id,
            Status = ChangeStatus.Completed,
            PlannedStartUtc = now.AddHours(-10),
            PlannedEndUtc = now.AddHours(-9),
            ActualCompletedAtUtc = now.AddHours(-9),
            CreatedByUserId = user.Id,
            CreatedAtUtc = now.AddHours(-11),
            UpdatedAtUtc = now.AddHours(-9)
        };

        await using (var seedDb = new SqliteAppDbContext(options))
        {
            seedDb.Teams.Add(team);
            seedDb.AppUsers.Add(user);
            seedDb.ManagedSystems.AddRange(mes, erp);
            seedDb.SystemDependencies.Add(new SystemDependency
            {
                SourceSystemId = mes.Id,
                TargetSystemId = erp.Id,
                DependencyType = DependencyType.DependsOn
            });
            seedDb.ChangeRequests.AddRange(directChange, upstreamChange);
            await seedDb.SaveChangesAsync();
        }

        var service = new IncidentLookupService(
            factory,
            new DependencyGraphResolver(),
            new AuditWriter(clock),
            clock);

        var result = await service.SearchAsync(new IncidentLookupQuery(now.AddHours(-72), now, mes.Id, HopDepth: 1));

        Assert.Single(result.DirectChanges);
        Assert.Equal(directChange.Id, result.DirectChanges[0].Change.Id);
        Assert.Single(result.RelatedSystemChanges);
        Assert.Equal(upstreamChange.Id, result.RelatedSystemChanges[0].Change.Id);

        var actor = new CurrentUserInfo(user.Id, user.Username, user.DisplayName, "", user.Role, team.Id, team.Name);
        await service.FlagAsIncidentCauseAsync(upstreamChange.Id, "https://inc.internal/101", "Triggered timeout", actor);

        await using var verifyDb = new SqliteAppDbContext(options);
        var flagged = await verifyDb.ChangeRequests.FirstAsync(c => c.Id == upstreamChange.Id);
        Assert.True(flagged.CausedIncident);
        Assert.True(flagged.NeedsPostReview);
        Assert.True(await verifyDb.AuditEvents.AnyAsync(a => a.ChangeRequestId == upstreamChange.Id && a.EventType == AuditEventType.FlaggedAsIncidentCause));
    }

    private sealed class InMemorySqliteFactory(DbContextOptions<SqliteAppDbContext> options) : IAppDbContextFactory
    {
        public Task<IAppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IAppDbContext>(new SqliteAppDbContext(options));
    }

    private sealed class FixedClock(DateTime utcNow) : IDateTimeProvider
    {
        public DateTime UtcNow { get; } = utcNow;
    }
}

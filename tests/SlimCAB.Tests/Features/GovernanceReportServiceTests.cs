using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Governance;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Infrastructure.Persistence;

namespace SlimCAB.Tests.Features;

public class GovernanceReportServiceTests
{
    [Fact]
    public async Task BuildReportAsync_HandlesEmptyPeriodWithoutDivisionByZero()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;
        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
        }

        var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        var service = new GovernanceReportService(new TestFactory(options), new FixedClock(now));
        var report = await service.BuildReportAsync(new ReportFilterQuery(now.AddDays(-30), now));

        Assert.Equal(0, report.TotalChanges);
        Assert.Equal(0.0, report.ChangeFailureRatePercent);
        Assert.Equal(0.0, report.EmergencyRatioPercent);
        Assert.Equal(100.0, report.FeedbackCompletionRatePercent);
    }

    [Fact]
    public async Task BuildReportAsync_ComputesKpisAccurately()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        var team = new Team { Id = Guid.NewGuid(), Name = "ERP", ShortCode = "ERP" };
        var user = new AppUser { Id = Guid.NewGuid(), Username = "bob", DisplayName = "Bob", TeamId = team.Id };
        var sys = new ManagedSystem { Id = Guid.NewGuid(), Name = "ERP Core", Code = "ERP", OwnerTeamId = team.Id };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.Add(team);
            db.AppUsers.Add(user);
            db.ManagedSystems.Add(sys);
            db.ChangeRequests.AddRange(
                new ChangeRequest
                {
                    Title = "Standard patch",
                    Summary = "Routine",
                    SubmittingTeamId = team.Id,
                    Category = ChangeCategory.Standard,
                    Status = ChangeStatus.Completed,
                    CreatedAtUtc = now.AddHours(-26),
                    PlannedStartUtc = now.AddHours(-2),
                    PlannedEndUtc = now.AddHours(-1),
                    ActualCompletedAtUtc = now.AddHours(-1),
                    CreatedByUserId = user.Id,
                    AffectedSystems = [new ChangeAffectedSystem { ManagedSystemId = sys.Id }]
                },
                new ChangeRequest
                {
                    Title = "Emergency fix",
                    Summary = "Hotfix",
                    SubmittingTeamId = team.Id,
                    Category = ChangeCategory.Emergency,
                    Status = ChangeStatus.RolledBack,
                    CausedIncident = true,
                    FreezeExceptionReason = "Critical outage",
                    CreatedAtUtc = now.AddHours(-6),
                    PlannedStartUtc = now.AddHours(-4),
                    PlannedEndUtc = now.AddHours(-3),
                    ActualCompletedAtUtc = now.AddHours(-3),
                    CreatedByUserId = user.Id,
                    AffectedSystems = [new ChangeAffectedSystem { ManagedSystemId = sys.Id }]
                });
            await db.SaveChangesAsync();
        }

        var service = new GovernanceReportService(new TestFactory(options), new FixedClock(now));
        var report = await service.BuildReportAsync(new ReportFilterQuery(now.AddDays(-7), now));

        Assert.Equal(2, report.TotalChanges);
        Assert.Equal(1, report.StandardCount);
        Assert.Equal(1, report.EmergencyCount);
        Assert.Equal(50.0, report.ChangeFailureRatePercent);
        Assert.Equal(50.0, report.EmergencyRatioPercent);
        Assert.Equal(1, report.FreezeExceptionsCount);
        Assert.Equal(100.0, report.FeedbackCompletionRatePercent);
        Assert.Equal(13.0, report.AverageLeadTimeHours);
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

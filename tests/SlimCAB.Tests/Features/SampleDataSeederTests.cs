using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Governance;
using SlimCAB.Application.Features.IncidentLookup;
using SlimCAB.Domain.Services;
using SlimCAB.Infrastructure.Auth;
using SlimCAB.Infrastructure.Persistence;

namespace SlimCAB.Tests.Features;

public class SampleDataSeederTests
{
    [Fact]
    public async Task SeedAsync_PopulatesRealistic30DayDatasetIdempotently()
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

        var factory = new TestFactory(options);
        var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        var clock = new FixedClock(now);
        var seeder = new SampleDataSeeder(factory, new PasswordHasherService(), clock);

        var first = await seeder.SeedAsync();
        Assert.False(first.AlreadySeeded);
        Assert.True(first.ChangesCreated >= 40);
        Assert.Equal(12, first.SystemsCreated);
        Assert.Equal(3, first.MeetingsCreated);

        // Second invocation must be idempotent
        var second = await seeder.SeedAsync();
        Assert.True(second.AlreadySeeded);
        Assert.Equal(0, second.ChangesCreated);

        // Verify GovernanceReportService and IncidentLookupService produce rich output on seeded data
        var reportService = new GovernanceReportService(factory, clock);
        var report = await reportService.BuildReportAsync(new ReportFilterQuery(now.AddDays(-35), now.AddDays(10)));
        Assert.True(report.TotalChanges >= 35);
        Assert.True(report.EmergencyCount >= 3);
        Assert.True(report.FreezeExceptionsCount >= 2);
        Assert.True(report.ClosedMeetingsCount == 3);

        await using var verifyDb = new SqliteAppDbContext(options);
        var mesLine1 = await verifyDb.ManagedSystems.FirstAsync(s => s.Code == "MES-LINE1");

        var incidentService = new IncidentLookupService(factory, new DependencyGraphResolver(), new AuditWriter(clock), clock);
        var lookup = await incidentService.SearchAsync(new IncidentLookupQuery(now.AddHours(-72), now.AddHours(6), mesLine1.Id, HopDepth: 2));

        // EDI-GW is 1-hop upstream of MES-LINE1 and has a change within the last 28h; MES-LABEL is 1-hop downstream with a change 12h ago
        Assert.NotEmpty(lookup.RelatedSystemChanges);
    }

    private sealed class TestFactory(DbContextOptions<SqliteAppDbContext> options) : IDbContextFactory<AppDbContext>, IAppDbContextFactory
    {
        public AppDbContext CreateDbContext() => new SqliteAppDbContext(options);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<AppDbContext>(new SqliteAppDbContext(options));

        async Task<IAppDbContext> IAppDbContextFactory.CreateDbContextAsync(CancellationToken cancellationToken)
            => await CreateDbContextAsync(cancellationToken);
    }

    private sealed class FixedClock(DateTime utcNow) : IDateTimeProvider
    {
        public DateTime UtcNow { get; } = utcNow;
    }
}

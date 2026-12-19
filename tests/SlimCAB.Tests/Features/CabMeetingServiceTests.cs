using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.CabMeeting;
using SlimCAB.Application.Features.Catalog;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;
using SlimCAB.Infrastructure.Persistence;
using SlimCAB.Infrastructure.Realtime;

namespace SlimCAB.Tests.Features;

public class CabMeetingServiceTests
{
    [Fact]
    public async Task Meeting_SupportsOptionalTimeboxDeduplicatedChecklistCommentsAndClarify()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        var now = new DateTime(2026, 12, 18, 9, 0, 0, DateTimeKind.Utc);
        var team = new Team { Id = Guid.NewGuid(), Name = "Platform", ShortCode = "PLAT" };
        var mod = new AppUser { Id = Guid.NewGuid(), Username = "mod", DisplayName = "Sarah Mod", TeamId = team.Id, Role = UserRole.Moderator };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.Add(team);
            db.AppUsers.Add(mod);
            await db.SaveChangesAsync();
        }

        var factory = new TestFactory(options);
        var clock = new FixedClock(now);
        var catalog = new CatalogService(factory, new DependencyGraphResolver());
        var queryService = new ChangeQueryService(factory, new ConflictDetector(new DependencyGraphResolver()), new UrlPatternMatcher(), clock);
        var auditWriter = new AuditWriter(clock);
        var commandService = new ChangeCommandService(factory, queryService, new ChangeStateMachine(), auditWriter, clock);
        var meetingService = new CabMeetingService(factory, new CabAgendaBuilder(), queryService, auditWriter, new InMemoryMeetingSyncService(), clock);
        var actor = new CurrentUserInfo(mod.Id, mod.Username, mod.DisplayName, "", UserRole.Moderator, team.Id, team.Name);
        var adminActor = new CurrentUserInfo(mod.Id, mod.Username, mod.DisplayName, "", UserRole.Admin, team.Id, team.Name);

        var sysAId = await catalog.UpsertSystemAsync(new UpsertSystemRequest(
            null, "System A", "SYS-A", "", team.Id, SystemCriticality.Medium, [],
            ["Unit Tests", "E2E Tests", "Runbook Update"]), actor: adminActor);
        var sysBId = await catalog.UpsertSystemAsync(new UpsertSystemRequest(
            null, "System B", "SYS-B", "", team.Id, SystemCriticality.Medium, [],
            ["e2e tests", "Manual Tests"]), actor: adminActor);

        var saved = await commandService.SaveAsync(new SaveChangeRequest(
            null, "Multi-System Release", "Update A and B", team.Id, [sysAId, sysBId], [], ChangeCategory.Normal, false,
            now.AddDays(1), now.AddDays(1).AddHours(1), ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "", "", "", []), actor);
        Assert.True(saved.Success);

        // Start meeting with disabled timebox (0)
        var meetingId = await meetingService.StartMeetingAsync(0, false, actor);
        var active = await meetingService.GetActiveMeetingAsync();
        Assert.NotNull(active);
        Assert.Equal(0, active!.TimeboxSecondsPerItem);

        var item = Assert.Single(active.Items);
        // Deduplicated union of System A + System B (E2E Tests appears once)
        Assert.Equal(["Unit Tests", "E2E Tests", "Runbook Update", "Manual Tests"], item.ChecklistItems);
        Assert.Empty(item.CheckedChecklistItems);

        // Toggle checklist item on and verify persisted
        await meetingService.ToggleChecklistItemAsync(meetingId, item.Id, "Unit Tests", actor);
        await meetingService.ToggleChecklistItemAsync(meetingId, item.Id, "E2E Tests", actor);
        active = await meetingService.GetActiveMeetingAsync();
        Assert.Equal(["Unit Tests", "E2E Tests"], active!.Items[0].CheckedChecklistItems);

        // Post persistent comment during meeting
        var commentRes = await meetingService.AddMeetingCommentAsync(meetingId, saved.ChangeId!.Value, "Reviewed monitoring plan.", actor);
        Assert.True(commentRes.Success);

        // Clarify without comment fails
        var emptyClarify = await meetingService.RecordDecisionAsync(
            new RecordCabDecisionRequest(meetingId, item.Id, CabItemDecision.NeedsClarification, [], "   ", [team.Name]),
            actor);
        Assert.False(emptyClarify.Success);

        // Clarify with comment succeeds and persists comment
        var validClarify = await meetingService.RecordDecisionAsync(
            new RecordCabDecisionRequest(meetingId, item.Id, CabItemDecision.NeedsClarification, [], "Confirm failover window.", [team.Name]),
            actor);
        Assert.True(validClarify.Success);

        // Close meeting and verify minutes include checklist progress and comments
        var closed = await meetingService.CloseMeetingAsync(meetingId, "Good session", actor);
        Assert.NotNull(closed);
        Assert.Contains("[Checklist: 2/4]", closed!.SummaryMarkdownSnapshot);
        Assert.Contains("Reviewed monitoring plan.", closed.SummaryMarkdownSnapshot);
        Assert.Contains("Confirm failover window.", closed.SummaryMarkdownSnapshot);
        Assert.Equal(2, closed.Items[0].Comments.Count);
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

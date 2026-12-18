using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;
using SlimCAB.Infrastructure.Persistence;

namespace SlimCAB.Tests.Features;

public class ChangeCommandServiceTests
{
    [Fact]
    public async Task SaveAsync_UpdatesExistingDraftAndReconcilesSystemsSitesAndLinks()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        var now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
        var team = new Team { Id = Guid.NewGuid(), Name = "Platform", ShortCode = "PLAT" };
        var site1 = new Site { Id = Guid.NewGuid(), Name = "Plant A", Code = "PA" };
        var site2 = new Site { Id = Guid.NewGuid(), Name = "Plant B", Code = "PB" };
        var user = new AppUser { Id = Guid.NewGuid(), Username = "dev1", DisplayName = "Developer One", TeamId = team.Id };
        var sys1 = new ManagedSystem { Id = Guid.NewGuid(), Name = "API Orders", Code = "API-ORD", OwnerTeamId = team.Id };
        var sys2 = new ManagedSystem { Id = Guid.NewGuid(), Name = "API Billing", Code = "API-BILL", OwnerTeamId = team.Id };
        var sys3 = new ManagedSystem { Id = Guid.NewGuid(), Name = "Auth SSO", Code = "AUTH-SSO", OwnerTeamId = team.Id };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.Add(team);
            db.Sites.AddRange(site1, site2);
            db.AppUsers.Add(user);
            db.ManagedSystems.AddRange(sys1, sys2, sys3);
            await db.SaveChangesAsync();
        }

        var clock = new FixedClock(now);
        var dbFactory = new TestFactory(options);
        var queryService = new ChangeQueryService(dbFactory, new ConflictDetector(new DependencyGraphResolver()), new UrlPatternMatcher(), clock);
        var commandService = new ChangeCommandService(dbFactory, queryService, new ChangeStateMachine(), new AuditWriter(clock), clock);
        var actor = new CurrentUserInfo(user.Id, user.Username, user.DisplayName, "", UserRole.TeamMember, team.Id, team.Name);

        var createResult = await commandService.SaveAsync(new SaveChangeRequest(
            Id: null,
            Title: "Initial Draft",
            Summary: "Initial notes",
            SubmittingTeamId: team.Id,
            AffectedSystemIds: [sys1.Id, sys2.Id],
            AffectedSiteIds: [site1.Id],
            Category: ChangeCategory.Normal,
            SaveAsDraft: true,
            PlannedStartUtc: null,
            PlannedEndUtc: null,
            ImpactLevel: ImpactLevel.None,
            DowntimeMinutes: 0,
            RiskLevel: RiskLevel.Low,
            TestStatus: TestStatus.TestedOnStaging,
            RollbackCapability: RollbackCapability.AutomatedOrSimple,
            RollbackNotes: "",
            StakeholdersToNotify: "",
            FreezeExceptionReason: "",
            ReferenceLinks: [new ReferenceLinkDto("https://tracker.local/CHG-1", "CHG-1")]), actor);

        Assert.True(createResult.Success);
        Assert.NotNull(createResult.ChangeId);

        var draftId = createResult.ChangeId!.Value;

        // Keep sys2 & site1, remove sys1, add sys3 & site2, update links
        var updateResult = await commandService.SaveAsync(new SaveChangeRequest(
            Id: draftId,
            Title: "Updated Draft",
            Summary: "Clarified scope",
            SubmittingTeamId: team.Id,
            AffectedSystemIds: [sys2.Id, sys3.Id],
            AffectedSiteIds: [site1.Id, site2.Id],
            Category: ChangeCategory.Standard,
            SaveAsDraft: true,
            PlannedStartUtc: null,
            PlannedEndUtc: null,
            ImpactLevel: ImpactLevel.BriefInterruption,
            DowntimeMinutes: 10,
            RiskLevel: RiskLevel.Medium,
            TestStatus: TestStatus.VerifiedInProductionLike,
            RollbackCapability: RollbackCapability.ManualStepsRequired,
            RollbackNotes: "Revert config",
            StakeholdersToNotify: "Ops Shift",
            FreezeExceptionReason: "",
            ReferenceLinks: [new ReferenceLinkDto("https://tracker.local/CHG-2", "CHG-2")]), actor);

        Assert.True(updateResult.Success);
        Assert.Equal(draftId, updateResult.ChangeId);

        var detail = await queryService.GetDetailAsync(draftId);
        Assert.NotNull(detail);
        Assert.Equal("Updated Draft", detail!.Change.Title);
        Assert.Equal("Clarified scope", detail.Change.Summary);
        Assert.Equal(ChangeStatus.Draft, detail.Change.Status);
        Assert.Equal(["API-BILL", "AUTH-SSO"], detail.Change.AffectedSystems.Select(s => s.Code).ToList());
        Assert.Equal(new[] { site1.Id, site2.Id }.OrderBy(x => x), detail.AffectedSiteIds.OrderBy(x => x));
        Assert.Single(detail.Change.ReferenceLinks);
        Assert.Equal("CHG-2", detail.Change.ReferenceLinks[0].Label);
        Assert.Contains(detail.AuditHistory, a => a.EventType == AuditEventType.Updated);
    }

    [Fact]
    public async Task SaveAsync_PromotesEditedDraftToScheduled()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        var now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
        var team = new Team { Id = Guid.NewGuid(), Name = "Platform", ShortCode = "PLAT" };
        var user = new AppUser { Id = Guid.NewGuid(), Username = "dev1", DisplayName = "Developer One", TeamId = team.Id };
        var sys = new ManagedSystem { Id = Guid.NewGuid(), Name = "API Orders", Code = "API-ORD", OwnerTeamId = team.Id };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.Add(team);
            db.AppUsers.Add(user);
            db.ManagedSystems.Add(sys);
            await db.SaveChangesAsync();
        }

        var clock = new FixedClock(now);
        var dbFactory = new TestFactory(options);
        var queryService = new ChangeQueryService(dbFactory, new ConflictDetector(new DependencyGraphResolver()), new UrlPatternMatcher(), clock);
        var commandService = new ChangeCommandService(dbFactory, queryService, new ChangeStateMachine(), new AuditWriter(clock), clock);
        var actor = new CurrentUserInfo(user.Id, user.Username, user.DisplayName, "", UserRole.TeamMember, team.Id, team.Name);

        var draft = await commandService.SaveAsync(new SaveChangeRequest(
            null, "Draft Change", "", team.Id, [sys.Id], [], ChangeCategory.Normal, true,
            null, null, ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "", "", "", []), actor);

        Assert.True(draft.Success);

        var scheduled = await commandService.SaveAsync(new SaveChangeRequest(
            draft.ChangeId, "Ready Change", "Deploy v2", team.Id, [sys.Id], [], ChangeCategory.Normal, false,
            now.AddDays(1), now.AddDays(1).AddHours(1), ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "", "", "", []), actor);

        Assert.True(scheduled.Success);

        var detail = await queryService.GetDetailAsync(draft.ChangeId!.Value);
        Assert.NotNull(detail);
        Assert.Equal(ChangeStatus.Scheduled, detail!.Change.Status);
        Assert.Contains(detail.AuditHistory, a => a.EventType == AuditEventType.StatusChanged);
    }

    [Fact]
    public async Task SaveAsync_BlocksTeamMemberFromCreatingOrEditingOtherTeamsChanges()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        var now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
        var teamA = new Team { Id = Guid.NewGuid(), Name = "Platform", ShortCode = "PLAT" };
        var teamB = new Team { Id = Guid.NewGuid(), Name = "ERP", ShortCode = "ERP" };
        var userA = new AppUser { Id = Guid.NewGuid(), Username = "devA", DisplayName = "Dev A", TeamId = teamA.Id };
        var userB = new AppUser { Id = Guid.NewGuid(), Username = "devB", DisplayName = "Dev B", TeamId = teamB.Id };
        var noTeamUser = new AppUser { Id = Guid.NewGuid(), Username = "noteam", DisplayName = "No Team", TeamId = null };
        var modUser = new AppUser { Id = Guid.NewGuid(), Username = "mod", DisplayName = "Moderator", TeamId = teamA.Id, Role = UserRole.Moderator };
        var sys = new ManagedSystem { Id = Guid.NewGuid(), Name = "ERP Core", Code = "ERP", OwnerTeamId = teamB.Id };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.AddRange(teamA, teamB);
            db.AppUsers.AddRange(userA, userB, noTeamUser, modUser);
            db.ManagedSystems.Add(sys);
            await db.SaveChangesAsync();
        }

        var clock = new FixedClock(now);
        var dbFactory = new TestFactory(options);
        var queryService = new ChangeQueryService(dbFactory, new ConflictDetector(new DependencyGraphResolver()), new UrlPatternMatcher(), clock);
        var commandService = new ChangeCommandService(dbFactory, queryService, new ChangeStateMachine(), new AuditWriter(clock), clock);

        var actorA = new CurrentUserInfo(userA.Id, userA.Username, userA.DisplayName, "", UserRole.TeamMember, teamA.Id, teamA.Name);
        var actorB = new CurrentUserInfo(userB.Id, userB.Username, userB.DisplayName, "", UserRole.TeamMember, teamB.Id, teamB.Name);
        var actorNoTeam = new CurrentUserInfo(noTeamUser.Id, noTeamUser.Username, noTeamUser.DisplayName, "", UserRole.TeamMember, null, "");
        var actorMod = new CurrentUserInfo(modUser.Id, modUser.Username, modUser.DisplayName, "", UserRole.Moderator, teamA.Id, teamA.Name);

        // TeamMember without team cannot create changes
        var noTeamCreate = await commandService.SaveAsync(new SaveChangeRequest(
            null, "No Team Draft", "", teamA.Id, [sys.Id], [], ChangeCategory.Normal, true,
            null, null, ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "", "", "", []), actorNoTeam);
        Assert.False(noTeamCreate.Success);

        // TeamMember A cannot create a change for Team B
        var crossCreate = await commandService.SaveAsync(new SaveChangeRequest(
            null, "Cross Team Draft", "", teamB.Id, [sys.Id], [], ChangeCategory.Normal, true,
            null, null, ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "", "", "", []), actorA);
        Assert.False(crossCreate.Success);

        // TeamMember B creates a draft for Team B
        var draftB = await commandService.SaveAsync(new SaveChangeRequest(
            null, "Team B Draft", "Notes", teamB.Id, [sys.Id], [], ChangeCategory.Normal, true,
            null, null, ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "", "", "", []), actorB);
        Assert.True(draftB.Success);

        // TeamMember A cannot edit or schedule Team B's draft
        var crossEdit = await commandService.SaveAsync(new SaveChangeRequest(
            draftB.ChangeId, "Hijacked", "Notes", teamB.Id, [sys.Id], [], ChangeCategory.Normal, false,
            now.AddDays(1), now.AddDays(1).AddHours(1), ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "", "", "", []), actorA);
        Assert.False(crossEdit.Success);

        // TeamMember A creates own draft and cannot reassign it to Team B
        var draftA = await commandService.SaveAsync(new SaveChangeRequest(
            null, "Team A Draft", "Notes", teamA.Id, [sys.Id], [], ChangeCategory.Normal, true,
            null, null, ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "", "", "", []), actorA);
        Assert.True(draftA.Success);

        var reassignResult = await commandService.SaveAsync(new SaveChangeRequest(
            draftA.ChangeId, "Reassigned", "Notes", teamB.Id, [sys.Id], [], ChangeCategory.Normal, true,
            null, null, ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "", "", "", []), actorA);
        Assert.False(reassignResult.Success);

        // TeamMember A cannot submit outcome for Team B's change
        var crossOutcome = await commandService.SubmitOutcomeAsync(
            new SubmitOutcomeRequest(draftB.ChangeId!.Value, ChangeStatus.Completed, null, null, null),
            actorA);
        Assert.False(crossOutcome.Success);

        // Duplicating Team B's change as TeamMember A puts the draft into Team A
        var dupId = await commandService.DuplicateAsync(draftB.ChangeId!.Value, actorA);
        Assert.NotNull(dupId);
        var dupDetail = await queryService.GetDetailAsync(dupId!.Value);
        Assert.Equal(teamA.Id, dupDetail!.Change.SubmittingTeamId);

        // Moderator can edit and schedule Team B's draft
        var modEdit = await commandService.SaveAsync(new SaveChangeRequest(
            draftB.ChangeId, "Team B Scheduled", "Moderated", teamB.Id, [sys.Id], [], ChangeCategory.Normal, false,
            now.AddDays(2), now.AddDays(2).AddHours(1), ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "", "", "", []), actorMod);
        Assert.True(modEdit.Success);
    }

    [Fact]
    public async Task AddCommentAndPreserveInReviewStatus_WorkAsExpected()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        var now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
        var teamA = new Team { Id = Guid.NewGuid(), Name = "Platform", ShortCode = "PLAT" };
        var teamB = new Team { Id = Guid.NewGuid(), Name = "ERP", ShortCode = "ERP" };
        var userA = new AppUser { Id = Guid.NewGuid(), Username = "devA", DisplayName = "Dev A", TeamId = teamA.Id };
        var modUser = new AppUser { Id = Guid.NewGuid(), Username = "mod", DisplayName = "Moderator", TeamId = teamA.Id, Role = UserRole.Moderator };
        var sys = new ManagedSystem { Id = Guid.NewGuid(), Name = "ERP Core", Code = "ERP", OwnerTeamId = teamB.Id };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.AddRange(teamA, teamB);
            db.AppUsers.AddRange(userA, modUser);
            db.ManagedSystems.Add(sys);
            await db.SaveChangesAsync();
        }

        var clock = new FixedClock(now);
        var dbFactory = new TestFactory(options);
        var queryService = new ChangeQueryService(dbFactory, new ConflictDetector(new DependencyGraphResolver()), new UrlPatternMatcher(), clock);
        var commandService = new ChangeCommandService(dbFactory, queryService, new ChangeStateMachine(), new AuditWriter(clock), clock);
        var actorA = new CurrentUserInfo(userA.Id, userA.Username, userA.DisplayName, "", UserRole.TeamMember, teamA.Id, teamA.Name);
        var actorMod = new CurrentUserInfo(modUser.Id, modUser.Username, modUser.DisplayName, "", UserRole.Moderator, teamA.Id, teamA.Name);

        var saved = await commandService.SaveAsync(new SaveChangeRequest(
            null, "InReview Change", "Initial", teamB.Id, [sys.Id], [], ChangeCategory.Normal, false,
            now.AddDays(1), now.AddDays(1).AddHours(1), ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "", "", "", []), actorMod);
        Assert.True(saved.Success);

        // Move change into InReview status directly to simulate active CAB meeting
        await using (var db = new SqliteAppDbContext(options))
        {
            var cr = await db.ChangeRequests.FirstAsync(c => c.Id == saved.ChangeId!.Value);
            cr.Status = ChangeStatus.InReview;
            await db.SaveChangesAsync();
        }

        // Moderator edit during CAB must preserve InReview status
        var modEdit = await commandService.SaveAsync(new SaveChangeRequest(
            saved.ChangeId, "InReview Change Updated", "Refined during CAB", teamB.Id, [sys.Id], [], ChangeCategory.Normal, false,
            now.AddDays(1), now.AddDays(1).AddHours(2), ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "", "", "", []), actorMod);
        Assert.True(modEdit.Success);

        // TeamMember A can add comment cross-team
        var commentResult = await commandService.AddCommentAsync(saved.ChangeId!.Value, "Please verify monitoring alert threshold.", actorA);
        Assert.True(commentResult.Success);
        Assert.NotNull(commentResult.Comment);

        var detail = await queryService.GetDetailAsync(saved.ChangeId.Value);
        Assert.NotNull(detail);
        Assert.Equal(ChangeStatus.InReview, detail!.Change.Status);
        Assert.Single(detail.Comments);
        Assert.Equal("Please verify monitoring alert threshold.", detail.Comments[0].Body);
        Assert.Contains(detail.AuditHistory, a => a.EventType == AuditEventType.CommentAdded);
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

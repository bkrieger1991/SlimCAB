using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Admin;
using SlimCAB.Application.Features.CabMeeting;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;
using SlimCAB.Infrastructure.Auth;
using SlimCAB.Infrastructure.Integrations;
using SlimCAB.Infrastructure.Persistence;
using SlimCAB.Infrastructure.Realtime;

namespace SlimCAB.Tests.Features;

public class ExternalIntegrationSyncServiceTests
{
    [Fact]
    public async Task SyncAndRoutingCascade_HandlesMarkerHintsSsoUrlRulesUnassignedClaiming_AndIdempotency()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        var now = new DateTime(2026, 12, 18, 14, 0, 0, DateTimeKind.Utc);
        var clock = new MutableClock(now);

        var teamErp = new Team { Id = Guid.NewGuid(), Name = "ERP & Finance", ShortCode = "ERP" };
        var teamMes = new Team { Id = Guid.NewGuid(), Name = "MES Production", ShortCode = "MES" };
        var teamInfra = new Team { Id = Guid.NewGuid(), Name = "Infrastructure", ShortCode = "INFRA" };

        var sysErp = new ManagedSystem { Id = Guid.NewGuid(), Name = "ERP Core", Code = "ERP-CORE", OwnerTeamId = teamErp.Id, Criticality = SystemCriticality.Medium };
        var sysMes = new ManagedSystem { Id = Guid.NewGuid(), Name = "MES Gateway", Code = "MES-GW", OwnerTeamId = teamMes.Id, Criticality = SystemCriticality.Medium };
        var sysInfra = new ManagedSystem { Id = Guid.NewGuid(), Name = "Identity SSO", Code = "IAM-SSO", OwnerTeamId = teamInfra.Id, Criticality = SystemCriticality.Critical };

        var urlRuleInfra = new UrlMatchRule
        {
            Id = Guid.NewGuid(),
            ManagedSystemId = sysInfra.Id,
            Pattern = "github.corp.internal/org/iam-sso/*",
            PatternType = UrlPatternType.Prefix,
            LabelTemplate = "IAM PR #{last}",
            Priority = 10,
            IsActive = true
        };

        var adminUser = new AppUser { Id = Guid.NewGuid(), Username = "admin", DisplayName = "Admin", Email = "admin@corp.internal", Role = UserRole.Admin, TeamId = teamInfra.Id, IsActive = true };
        var aliceModErp = new AppUser { Id = Guid.NewGuid(), Username = "alice", DisplayName = "Alice ERP", Email = "alice@corp.internal", Role = UserRole.Moderator, TeamId = teamErp.Id, IsActive = true };
        var bobMes = new AppUser { Id = Guid.NewGuid(), Username = "bob", DisplayName = "Bob MES", Email = "bob@corp.internal", Role = UserRole.TeamMember, TeamId = teamMes.Id, IsActive = true };

        // Pre-existing manually created change with PR #99 link to verify manual-URL deduplication
        var manualChange = new ChangeRequest
        {
            Id = Guid.NewGuid(),
            Title = "Manual Pre-Registered Change",
            Summary = "Created manually by developer before sync",
            SubmittingTeamId = teamErp.Id,
            Category = ChangeCategory.Normal,
            Status = ChangeStatus.Scheduled,
            PlannedStartUtc = now.AddDays(2),
            PlannedEndUtc = now.AddDays(2).AddHours(1),
            CreatedByUserId = aliceModErp.Id,
            CreatedAtUtc = now.AddHours(-1),
            UpdatedAtUtc = now.AddHours(-1),
            AffectedSystems = [new ChangeAffectedSystem { ManagedSystemId = sysErp.Id }],
            ReferenceLinks = [new ChangeReferenceLink { Url = "https://github.corp.internal/org/erp/pull/99", Label = "PR #99" }]
        };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.AddRange(teamErp, teamMes, teamInfra);
            db.ManagedSystems.AddRange(sysErp, sysMes, sysInfra);
            db.UrlMatchRules.Add(urlRuleInfra);
            db.AppUsers.AddRange(adminUser, aliceModErp, bobMes);
            db.ChangeRequests.Add(manualChange);
            await db.SaveChangesAsync();
        }

        var factory = new TestFactory(options);
        var protector = new DataProtectionTokenProtector(new EphemeralDataProtectionProvider());
        var urlValidator = new ExternalUrlValidator();
        var auditWriter = new AuditWriter(clock);
        var adminActor = new CurrentUserInfo(adminUser.Id, adminUser.Username, adminUser.DisplayName, adminUser.Email, UserRole.Admin, teamInfra.Id, teamInfra.Name);
        var aliceActor = new CurrentUserInfo(aliceModErp.Id, aliceModErp.Username, aliceModErp.DisplayName, aliceModErp.Email, UserRole.Moderator, teamErp.Id, teamErp.Name);
        var bobActor = new CurrentUserInfo(bobMes.Id, bobMes.Username, bobMes.DisplayName, bobMes.Email, UserRole.TeamMember, teamMes.Id, teamMes.Name);

        var adminService = new ExternalIntegrationAdminService(factory, protector, urlValidator, auditWriter, clock);
        var (createdOk, integrationId, createErr) = await adminService.UpsertAsync(new UpsertExternalIntegrationRequest(
            Id: null,
            Name: "GitHub Enterprise Monorepo & Services",
            ProviderType: ExternalProviderType.GitHub,
            BaseUrl: "https://github.corp.internal",
            AuthMode: ExternalAuthMode.BearerToken,
            AuthUsername: "",
            NewPlaintextToken: "ghp_ReadOnlyEnterpriseSecretToken4321",
            ScopeFilter: "org",
            LabelMarkersCsv: "cab-relevant",
            TitleMarkersCsv: "[CAB]",
            BodyMarkersCsv: "[x] CAB-relevant",
            LookbackDays: 14,
            IncludeDraftPullRequests: false,
            ImportMode: IntegrationImportMode.ScheduledTbd,
            DefaultCategory: ChangeCategory.Normal,
            DefaultTeamId: null,
            DefaultManagedSystemId: null,
            PollingIntervalMinutes: 15,
            IsActive: true), adminActor);

        Assert.True(createdOk, createErr);
        Assert.NotNull(integrationId);

        // Verify token is encrypted in DB and masked in DTO
        var dtos = await adminService.GetIntegrationsAsync();
        var dto = Assert.Single(dtos);
        Assert.True(dto.HasStoredToken);
        Assert.Equal("••••4321", dto.MaskedTokenHint);

        await using (var verifyDb = new SqliteAppDbContext(options))
        {
            var rawEntity = await verifyDb.ExternalIntegrations.FirstAsync();
            Assert.DoesNotContain("ghp_ReadOnly", rawEntity.EncryptedToken, StringComparison.Ordinal);
        }

        var stubSource = new StubExternalChangeSource(ExternalProviderType.GitHub)
        {
            NextOutcome = ExternalFetchOutcome.Ok([
                // 1. Tier 1: Marker code hint [CAB:MES-GW] -> Scheduled (TBD) because Medium criticality passes ScheduledTbd validation
                new ExternalRawItem(
                    "gh:pr:1", "monorepo#101", "[CAB:MES-GW] Update PLC polling buffer",
                    "Reduces jitter on line 4", "https://github.corp.internal/org/monorepo/pull/101",
                    "PR Open", false, [], "external.contractor@vendor.com", "ext1", "Contractor", now.AddHours(-2)),

                // 2. Tier 2: Author SSO email match (Alice -> ERP team), no system resolved -> Graceful fallback to Draft!
                new ExternalRawItem(
                    "gh:pr:2", "monorepo#102", "[CAB] Adjust ledger export batch",
                    "Batch window optimization", "https://github.corp.internal/org/monorepo/pull/102",
                    "PR Open", false, [], "alice@corp.internal", "alice", "Alice ERP", now.AddHours(-2)),

                // 3. Tier 3: URL Match Rule -> IAM-SSO (Critical system requires RollbackNotes when Scheduled -> Graceful fallback to Draft!)
                new ExternalRawItem(
                    "gh:pr:3", "iam-sso#103", "Rotate OIDC signing key",
                    "- [x] CAB-relevant", "https://github.corp.internal/org/iam-sso/pull/103",
                    "PR Open", false, [], "", "unknown-dev", "Unknown", now.AddHours(-2)),

                // 4. Tier 4: Completely unmapped -> Unassigned Draft!
                new ExternalRawItem(
                    "gh:pr:4", "shared-tools#104", "Shared telemetry collector bump",
                    "Collector v2", "https://github.corp.internal/org/shared-tools/pull/104",
                    "PR Open", false, ["cab-relevant"], "", "unknown-dev2", "Unknown 2", now.AddHours(-2)),

                // 5. Already manually registered via ReferenceLink URL -> must link without duplicating!
                new ExternalRawItem(
                    "gh:pr:99", "erp#99", "[CAB] Duplicate candidate",
                    "Should not create a second change", "https://github.corp.internal/org/erp/pull/99/",
                    "PR Merged", false, ["cab-relevant"], "alice@corp.internal", "alice", "Alice", now.AddHours(-1))
            ])
        };

        var syncService = new ExternalIntegrationSyncService(
            factory,
            [stubSource],
            protector,
            urlValidator,
            new ExternalMarkerMatcher(),
            new UrlPatternMatcher(),
            new ChangeStateMachine(),
            auditWriter,
            clock,
            new ExternalSyncConcurrencyGate());

        // Dry-run preview must NOT write any changes to DB
        var preview = await syncService.TestAndPreviewAsync(new PreviewExternalIntegrationRequest(
            integrationId, dto.Name, dto.ProviderType, dto.BaseUrl, dto.AuthMode, dto.AuthUsername,
            UnsavedPlaintextToken: null, dto.ScopeFilter, dto.LabelMarkersCsv, dto.TitleMarkersCsv, dto.BodyMarkersCsv,
            dto.LookbackDays, dto.IncludeDraftPullRequests, dto.ImportMode, dto.DefaultCategory, null, null), adminActor);

        Assert.True(preview.ConnectionSucceeded);
        Assert.Equal(5, preview.MatchedCount);
        Assert.Contains(preview.Matches, m => m.DisplayKey == "erp#99" && m.AlreadyImportedOrLinked);

        await using (var checkDb = new SqliteAppDbContext(options))
        {
            Assert.Equal(1, await checkDb.ChangeRequests.CountAsync()); // Still only the 1 manual change!
        }

        // Execute actual sync
        var run1 = await syncService.SyncConnectionAsync(integrationId.Value, adminActor, isManualTrigger: true);
        Assert.True(run1.Succeeded);
        Assert.Equal(4, run1.ImportedCount);
        Assert.Equal(1, run1.AlreadyKnownCount);

        var queryService = new ChangeQueryService(factory, new ConflictDetector(new DependencyGraphResolver()), new UrlPatternMatcher(), clock);
        var commandService = new ChangeCommandService(factory, queryService, new ChangeStateMachine(), auditWriter, clock);
        var userAdminService = new UserAdminService(factory, new PasswordHasherService(), new PasswordPolicyValidator(), auditWriter);

        // Verify internal system-integration user is hidden from admin user management list
        var visibleUsers = await userAdminService.GetUsersAsync();
        Assert.DoesNotContain(visibleUsers, u => u.Username == UserAdminService.SystemIntegrationUsername);

        var allChanges = await queryService.GetChangesAsync(new ChangeFilterQuery(IncludeCompleted: true));
        Assert.Equal(5, allChanges.Count);

        // Verify Case 1: Marker hint [CAB:MES-GW] -> Scheduled (TBD), stripped marker, prefixed key
        var pr101 = Assert.Single(allChanges, c => c.ExternalDisplayKey == "monorepo#101");
        Assert.Equal("monorepo#101: Update PLC polling buffer", pr101.Title);
        Assert.Equal(teamMes.Id, pr101.SubmittingTeamId);
        Assert.Equal("MES-GW", Assert.Single(pr101.AffectedSystems).Code);
        Assert.Equal(ChangeStatus.Scheduled, pr101.Status);
        Assert.Null(pr101.PlannedStartUtc);

        // Verify Case 2: Author SSO match -> Alice's team (ERP) & CreatedByUserId == Alice (Four-Eyes!)
        var pr102 = Assert.Single(allChanges, c => c.ExternalDisplayKey == "monorepo#102");
        Assert.Equal(teamErp.Id, pr102.SubmittingTeamId);
        Assert.Equal(aliceModErp.Id, pr102.CreatedByUserId);
        Assert.Equal(ChangeStatus.Draft, pr102.Status);

        // Verify Case 3: URL Match Rule -> Critical system IAM-SSO -> fell back to Draft + custom URL rule label
        var pr103 = Assert.Single(allChanges, c => c.ExternalDisplayKey == "iam-sso#103");
        Assert.Equal(teamInfra.Id, pr103.SubmittingTeamId);
        Assert.Equal("IAM-SSO", Assert.Single(pr103.AffectedSystems).Code);
        Assert.Equal("IAM PR #103", Assert.Single(pr103.ReferenceLinks).Label);
        Assert.Equal(ChangeStatus.Draft, pr103.Status);

        // Verify Case 4: Unassigned Draft -> Bob claims it for MES!
        var pr104 = Assert.Single(allChanges, c => c.ExternalDisplayKey == "shared-tools#104");
        Assert.True(pr104.IsUnassigned);
        Assert.Empty(pr104.AffectedSystems);

        var (claimOk, claimErr) = await commandService.ClaimUnassignedDraftAsync(pr104.Id, null, bobActor);
        Assert.True(claimOk, claimErr);
        var claimedDetail = await queryService.GetDetailAsync(pr104.Id);
        Assert.Equal(teamMes.Id, claimedDetail!.Change.SubmittingTeamId);

        // Cancel pr103 and edit pr101 title in SlimCAB, then re-sync with external status changed to PR Merged:
        // Verify SlimCAB fields are NEVER overwritten and Canceled change is NEVER resurrected!
        await commandService.SubmitOutcomeAsync(
            new SubmitOutcomeRequest(pr103.Id, ChangeStatus.Canceled, "Not needed", null, null),
            adminActor);

        stubSource.NextOutcome = ExternalFetchOutcome.Ok([
            new ExternalRawItem(
                "gh:pr:1", "monorepo#101", "[CAB:MES-GW] Externally renamed PR title",
                "Changed externally", "https://github.corp.internal/org/monorepo/pull/101",
                "PR Merged", false, [], "", "ext1", "Contractor", now),
            new ExternalRawItem(
                "gh:pr:3", "iam-sso#103", "Rotate OIDC signing key",
                "- [x] CAB-relevant", "https://github.corp.internal/org/iam-sso/pull/103",
                "PR Merged", false, [], "", "unknown-dev", "Unknown", now)
        ]);

        clock.UtcNow = now.AddMinutes(5);
        var run2 = await syncService.SyncConnectionAsync(integrationId.Value, adminActor, isManualTrigger: true, bypassCooldown: true);
        Assert.True(run2.Succeeded);
        Assert.Equal(0, run2.ImportedCount);
        Assert.Equal(2, run2.UpdatedStatusCount);

        var pr101After = await queryService.GetDetailAsync(pr101.Id);
        Assert.Equal("monorepo#101: Update PLC polling buffer", pr101After!.Change.Title); // SlimCAB title preserved!
        Assert.Equal("PR Merged", pr101After.Change.ExternalStatus); // Informative external badge updated!

        var pr103After = await queryService.GetDetailAsync(pr103.Id);
        Assert.Equal(ChangeStatus.Canceled, pr103After!.Change.Status); // Canceled status preserved!

        // Verify Four-Eyes principle blocks Alice from approving her own imported change (once scheduled)
        await commandService.SaveAsync(new SaveChangeRequest(
            pr102.Id, pr102.Title, "Scheduled by Alice", teamErp.Id, [sysErp.Id], [],
            ChangeCategory.Normal, SaveAsDraft: false, now.AddDays(1), now.AddDays(1).AddHours(1),
            ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "", "", "", pr102.ReferenceLinks), aliceActor);

        var meetingService = new CabMeetingService(
            factory, new CabAgendaBuilder(), queryService, auditWriter,
            new InMemoryMeetingSyncService(), clock,
            Options.Create(new SecurityOptions { EnforceFourEyesPrinciple = true }));

        var meetingId = await meetingService.StartMeetingAsync(90, false, adminActor);
        var meeting = await meetingService.GetMeetingByIdAsync(meetingId);
        var pr102Item = Assert.Single(meeting!.Items, i => i.Change.Id == pr102.Id);

        var selfApprove = await meetingService.RecordDecisionAsync(
            new RecordCabDecisionRequest(meetingId, pr102Item.Id, CabItemDecision.Approved, [], "", []),
            aliceActor);
        Assert.False(selfApprove.Success);
        Assert.Contains("Four-eyes", selfApprove.Error);
    }

    [Fact]
    public async Task SyncConnectionAsync_AutoPausesAfterThreeConsecutiveAuthFailures_ToPreventAccountLockout()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        var now = new DateTime(2026, 12, 18, 15, 0, 0, DateTimeKind.Utc);
        var clock = new MutableClock(now);
        var admin = new AppUser { Id = Guid.NewGuid(), Username = "admin", DisplayName = "Admin", Role = UserRole.Admin, IsActive = true };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.AppUsers.Add(admin);
            await db.SaveChangesAsync();
        }

        var factory = new TestFactory(options);
        var protector = new DataProtectionTokenProtector(new EphemeralDataProtectionProvider());
        var urlValidator = new ExternalUrlValidator();
        var auditWriter = new AuditWriter(clock);
        var adminActor = new CurrentUserInfo(admin.Id, admin.Username, admin.DisplayName, "", UserRole.Admin, null, "");

        var adminService = new ExternalIntegrationAdminService(factory, protector, urlValidator, auditWriter, clock);
        var (_, id, _) = await adminService.UpsertAsync(new UpsertExternalIntegrationRequest(
            null, "Jira Data Center", ExternalProviderType.Jira, "https://jira.corp.internal",
            ExternalAuthMode.BearerToken, "", "expired-pat-token-1234", "ERP",
            "cab-relevant", "", "", 14, false, IntegrationImportMode.Draft, ChangeCategory.Normal,
            null, null, 15, true), adminActor);

        var stubSource = new StubExternalChangeSource(ExternalProviderType.Jira)
        {
            NextOutcome = ExternalFetchOutcome.Fail("HTTP 401 Unauthorized", statusCode: 401, isAuthFailure: true)
        };

        var syncService = new ExternalIntegrationSyncService(
            factory, [stubSource], protector, urlValidator,
            new ExternalMarkerMatcher(), new UrlPatternMatcher(), new ChangeStateMachine(),
            auditWriter, clock, new ExternalSyncConcurrencyGate(),
            Options.Create(new IntegrationSecurityOptions { AutoPauseAuthFailureThreshold = 3 }));

        var r1 = await syncService.SyncConnectionAsync(id!.Value, triggeredBy: null, isManualTrigger: false);
        Assert.False(r1.AutoPaused);

        var r2 = await syncService.SyncConnectionAsync(id.Value, triggeredBy: null, isManualTrigger: false);
        Assert.False(r2.AutoPaused);

        var r3 = await syncService.SyncConnectionAsync(id.Value, triggeredBy: null, isManualTrigger: false);
        Assert.True(r3.AutoPaused);

        var configured = Assert.Single(await adminService.GetIntegrationsAsync());
        Assert.True(configured.IsAutoPaused);
        Assert.Equal(IntegrationSyncOutcome.AutoPausedAuthError, configured.LastSyncOutcome);

        // Background poller must skip auto-paused connections
        clock.UtcNow = now.AddHours(1);
        var dueResults = await syncService.PollDueIntegrationsAsync();
        Assert.Empty(dueResults);

        // Security audit query includes IntegrationUpdated events
        var secAudit = await new SecurityAuditQueryService(factory).GetRecentAsync();
        Assert.Contains(secAudit, e => e.EventType == AuditEventType.IntegrationUpdated && e.Summary.Contains("Auto-paused"));
    }

    private sealed class StubExternalChangeSource(ExternalProviderType providerType) : IExternalChangeSource
    {
        public ExternalProviderType ProviderType { get; } = providerType;
        public ExternalFetchOutcome NextOutcome { get; set; } = ExternalFetchOutcome.Ok([]);

        public Task<ExternalFetchOutcome> FetchItemsAsync(ExternalConnectionContext context, CancellationToken ct = default)
            => Task.FromResult(NextOutcome);
    }

    private sealed class TestFactory(DbContextOptions<SqliteAppDbContext> options) : IDbContextFactory<AppDbContext>, IAppDbContextFactory
    {
        public AppDbContext CreateDbContext() => new SqliteAppDbContext(options);

        public Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<AppDbContext>(new SqliteAppDbContext(options));

        async Task<IAppDbContext> IAppDbContextFactory.CreateDbContextAsync(CancellationToken cancellationToken)
            => await CreateDbContextAsync(cancellationToken);
    }

    private sealed class MutableClock(DateTime utcNow) : IDateTimeProvider
    {
        public DateTime UtcNow { get; set; } = utcNow;
    }
}

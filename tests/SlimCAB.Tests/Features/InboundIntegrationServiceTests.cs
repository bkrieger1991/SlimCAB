using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Admin;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;
using SlimCAB.Infrastructure.Persistence;

namespace SlimCAB.Tests.Features;

public class InboundIntegrationServiceTests
{
    [Fact]
    public async Task CreateRevokeAndIngest_EnforcesSha256HashingExpiryRoutingCascade_AndIdempotency()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        var now = new DateTime(2026, 12, 18, 16, 0, 0, DateTimeKind.Utc);
        var clock = new MutableClock(now);

        var teamErp = new Team { Id = Guid.NewGuid(), Name = "ERP & Finance", ShortCode = "ERP" };
        var teamOps = new Team { Id = Guid.NewGuid(), Name = "IT Operations", ShortCode = "OPS" };
        var sysErp = new ManagedSystem { Id = Guid.NewGuid(), Name = "ERP Core", Code = "ERP-CORE", OwnerTeamId = teamErp.Id, Criticality = SystemCriticality.Medium };
        var sysOps = new ManagedSystem { Id = Guid.NewGuid(), Name = "Firewall Edge", Code = "FW-EDGE", OwnerTeamId = teamOps.Id, Criticality = SystemCriticality.Medium };

        var admin = new AppUser { Id = Guid.NewGuid(), Username = "admin", DisplayName = "Admin", Role = UserRole.Admin, TeamId = teamOps.Id, IsActive = true };
        var aliceErp = new AppUser { Id = Guid.NewGuid(), Username = "alice", DisplayName = "Alice ERP", Email = "alice@corp.internal", Role = UserRole.Moderator, TeamId = teamErp.Id, IsActive = true };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.AddRange(teamErp, teamOps);
            db.ManagedSystems.AddRange(sysErp, sysOps);
            db.AppUsers.AddRange(admin, aliceErp);
            await db.SaveChangesAsync();
        }

        var factory = new TestFactory(options);
        var auditWriter = new AuditWriter(clock);
        var inboundService = new InboundIntegrationService(
            factory,
            new ExternalMarkerMatcher(),
            new UrlPatternMatcher(),
            new ChangeStateMachine(),
            auditWriter,
            clock);

        var adminActor = new CurrentUserInfo(admin.Id, admin.Username, admin.DisplayName, "", UserRole.Admin, teamOps.Id, teamOps.Name);

        // 1. Create scoped API key with 7-day expiration
        var created = await inboundService.CreateKeyAsync(
            new CreateInboundApiKeyRequest(
                Name: "GitLab CI Release Pipeline",
                DefaultImportMode: IntegrationImportMode.ScheduledTbd,
                DefaultCategory: ChangeCategory.Normal,
                DefaultTeamId: null,
                DefaultManagedSystemId: null,
                ExpiresAtUtc: now.AddDays(7)),
            adminActor);

        Assert.True(created.Success, created.Error);
        Assert.NotNull(created.OneTimePlaintextKey);
        Assert.StartsWith("scab_", created.OneTimePlaintextKey, StringComparison.Ordinal);

        // Verify plaintext key is NEVER stored in the database
        await using (var verifyDb = new SqliteAppDbContext(options))
        {
            var stored = await verifyDb.InboundApiKeys.FirstAsync();
            Assert.NotEqual(created.OneTimePlaintextKey, stored.KeyHashSha256);
            Assert.DoesNotContain(created.OneTimePlaintextKey, stored.KeyHashSha256, StringComparison.Ordinal);
            Assert.Equal(InboundIntegrationService.ComputeSha256Hex(created.OneTimePlaintextKey!), stored.KeyHashSha256);
        }

        // 2. Reject invalid API key
        var unauth = await inboundService.IngestAsync(
            "scab_InvalidWrongSecretKeyValue1234567890",
            new InboundChangeIngestRequest(Title: "Unauthorized attempt"));
        Assert.False(unauth.IsAuthenticated);

        // 3. Ingest change with explicit systemCodes + authorEmail -> Scheduled (TBD) & Four-Eyes CreatedByUserId
        var ingest1 = await inboundService.IngestAsync(
            created.OneTimePlaintextKey,
            new InboundChangeIngestRequest(
                Title: "Deploy ERP Billing v3.2",
                ExternalId: "pipeline-8821",
                DisplayKey: "erp-billing#8821",
                Summary: "Automated staging verification passed.",
                ReferenceUrl: "https://gitlab.corp.internal/erp/erp-billing/-/pipelines/8821",
                ExternalStatus: "Staging Passed",
                AuthorEmail: "alice@corp.internal",
                SystemCodes: ["ERP-CORE"]));

        Assert.True(ingest1.IsAuthenticated);
        Assert.True(ingest1.IsValid);
        Assert.True(ingest1.WasCreated);
        Assert.Equal(ChangeStatus.Scheduled, ingest1.Status);
        Assert.Equal("ERP & Finance", ingest1.ResolvedTeam);
        Assert.Equal(["ERP-CORE"], ingest1.ResolvedSystems);

        var queryService = new ChangeQueryService(factory, new ConflictDetector(new DependencyGraphResolver()), new UrlPatternMatcher(), clock);
        var detail1 = await queryService.GetDetailAsync(ingest1.ChangeId!.Value);
        Assert.NotNull(detail1);
        Assert.Equal(aliceErp.Id, detail1!.Change.CreatedByUserId);
        Assert.Equal("erp-billing#8821: Deploy ERP Billing v3.2", detail1.Change.Title);

        // 4. Re-sending same externalId is idempotent (WasCreated = false) and updates only ExternalStatus
        var duplicateIngest = await inboundService.IngestAsync(
            created.OneTimePlaintextKey,
            new InboundChangeIngestRequest(
                Title: "Changed Title That Must Not Overwrite",
                ExternalId: "pipeline-8821",
                ExternalStatus: "Ready for Prod"));

        Assert.True(duplicateIngest.IsAuthenticated);
        Assert.False(duplicateIngest.WasCreated);
        Assert.Equal(ingest1.ChangeId, duplicateIngest.ChangeId);

        var detail1After = await queryService.GetDetailAsync(ingest1.ChangeId.Value);
        Assert.Equal("erp-billing#8821: Deploy ERP Billing v3.2", detail1After!.Change.Title);
        Assert.Equal("Ready for Prod", detail1After.Change.ExternalStatus);

        // 5. Unmapped payload without team/system codes lands safely as Unassigned Draft
        var unassigned = await inboundService.IngestAsync(
            created.OneTimePlaintextKey,
            new InboundChangeIngestRequest(
                Title: "Manual SAN firmware maintenance",
                Summary: "Submitted from ops webhook"));

        Assert.True(unassigned.WasCreated);
        Assert.Equal(ChangeStatus.Draft, unassigned.Status);
        Assert.Equal("Unassigned", unassigned.ResolvedTeam);

        // 6. Expired key is rejected
        clock.UtcNow = now.AddDays(8);
        var expiredAttempt = await inboundService.IngestAsync(
            created.OneTimePlaintextKey,
            new InboundChangeIngestRequest(Title: "After expiry"));
        Assert.False(expiredAttempt.IsAuthenticated);

        // 7. Rewind clock & revoke key -> immediately rejected and audited
        clock.UtcNow = now.AddDays(1);
        var (revokedOk, _) = await inboundService.RevokeKeyAsync(created.KeyId!.Value, adminActor);
        Assert.True(revokedOk);

        var revokedAttempt = await inboundService.IngestAsync(
            created.OneTimePlaintextKey,
            new InboundChangeIngestRequest(Title: "After revocation"));
        Assert.False(revokedAttempt.IsAuthenticated);

        var secAudit = await new SecurityAuditQueryService(factory).GetRecentAsync();
        Assert.Contains(secAudit, a => a.EventType == AuditEventType.IntegrationUpdated && a.Summary.Contains("Revoked inbound API key"));
    }

    private sealed class TestFactory(DbContextOptions<SqliteAppDbContext> options) : IAppDbContextFactory
    {
        public Task<IAppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IAppDbContext>(new SqliteAppDbContext(options));
    }

    private sealed class MutableClock(DateTime utcNow) : IDateTimeProvider
    {
        public DateTime UtcNow { get; set; } = utcNow;
    }
}

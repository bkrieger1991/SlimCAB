using System.Net;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Admin;
using SlimCAB.Application.Features.CabMeeting;
using SlimCAB.Application.Features.Catalog;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Application.Features.Governance;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;
using SlimCAB.Infrastructure.Auth;
using SlimCAB.Infrastructure.Persistence;
using SlimCAB.Infrastructure.Realtime;

namespace SlimCAB.Tests.Security;

public sealed class EnterpriseAuditComplianceTests
{
    [Fact]
    public async Task AdminAndModeratorServices_FailClosed_WhenActorIsNullOrInsufficientRole()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;
        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
        }

        var factory = new TestFactory(options);
        var clock = new MutableClock(new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc));
        var audit = new AuditWriter(clock);
        var catalog = new CatalogService(factory, new DependencyGraphResolver(), audit);
        var freeze = new FreezeWindowService(factory, audit);
        var snippets = new CommentSnippetService(factory, audit);
        var users = new UserAdminService(factory, new PasswordHasherService(), new PasswordPolicyValidator(), audit);
        var query = new ChangeQueryService(factory, new ConflictDetector(new DependencyGraphResolver()), new UrlPatternMatcher(), clock);
        var meeting = new CabMeetingService(factory, new CabAgendaBuilder(), query, audit, new InMemoryMeetingSyncService(), clock);
        var retention = new AuthLogRetentionService(factory, audit, clock);

        var viewer = new CurrentUserInfo(Guid.NewGuid(), "viewer", "Viewer", "v@corp.local", UserRole.Viewer, null, string.Empty);
        var teamMember = new CurrentUserInfo(Guid.NewGuid(), "tm", "Team Member", "tm@corp.local", UserRole.TeamMember, null, string.Empty);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            catalog.UpsertTeamAsync(new UpsertTeamRequest(null, "Team", "TM", "#1985A1"), actor: null));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            catalog.UpsertTeamAsync(new UpsertTeamRequest(null, "Team", "TM", "#1985A1"), actor: teamMember));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            freeze.UpsertAsync(new UpsertFreezeWindowRequest(null, "F", "R", clock.UtcNow, clock.UtcNow.AddDays(1), FreezeSeverity.HardFreeze, true, [], []), actor: null));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            snippets.ArchiveSnippetAsync(Guid.NewGuid(), actor: null));
        var createRes = await users.CreateLocalUserAsync(new CreateLocalUserRequest("u1", "User", "u1@corp.local", UserRole.Viewer, null, "StrongPass!2026"), actor: null);
        Assert.False(createRes.Success);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            users.SetUserLockStateAsync(Guid.NewGuid(), true, null!));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            meeting.SetCurrentItemAsync(Guid.NewGuid(), Guid.NewGuid(), viewer));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            meeting.ConfirmTeamNoChangesAsync(Guid.NewGuid(), Guid.NewGuid(), teamMember));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            meeting.ToggleChecklistItemAsync(Guid.NewGuid(), Guid.NewGuid(), "Check", viewer));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            retention.PurgeExpiredAuthLogsAsync(90, actor: null, isBackgroundJob: false));
    }

    [Fact]
    public async Task UserAdminService_LocksAndUnlocksLocalAndOidcUsers_ResetsPassword_AndRevokesSessions()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;
        var now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        var hasher = new PasswordHasherService();

        var admin = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "admin.one",
            DisplayName = "Admin One",
            Email = "admin@corp.local",
            Role = UserRole.Admin,
            IsLocalAccount = true,
            IsActive = true,
            SecurityStamp = "stamp-admin",
            CreatedAtUtc = now
        };
        var localUser = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "local.dev",
            DisplayName = "Local Dev",
            Email = "local@corp.local",
            Role = UserRole.TeamMember,
            IsLocalAccount = true,
            IsActive = true,
            FailedLoginAttempts = 3,
            LockoutEndUtc = now.AddMinutes(10),
            SecurityStamp = "stamp-local-1",
            CreatedAtUtc = now
        };
        localUser.PasswordHash = hasher.HashPassword(localUser, "OldStrong!2026");

        var oidcUser = new AppUser
        {
            Id = Guid.NewGuid(),
            ExternalSubject = "https://idp.corp.local|sub-123",
            Username = "sso.user",
            DisplayName = "SSO User",
            Email = "sso@corp.local",
            Role = UserRole.TeamMember,
            IsLocalAccount = false,
            IsActive = true,
            SecurityStamp = "stamp-oidc-1",
            CreatedAtUtc = now
        };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.AppUsers.AddRange(admin, localUser, oidcUser);
            await db.SaveChangesAsync();
        }

        var service = new UserAdminService(
            new TestFactory(options),
            hasher,
            new PasswordPolicyValidator(),
            new AuditWriter(new MutableClock(now)));
        var adminActor = new CurrentUserInfo(admin.Id, admin.Username, admin.DisplayName, admin.Email, UserRole.Admin, null, string.Empty, true);

        // Lock & unlock OIDC user
        await service.SetUserLockStateAsync(oidcUser.Id, locked: true, adminActor);
        await using (var db = new SqliteAppDbContext(options))
        {
            var lockedOidc = await db.AppUsers.FirstAsync(u => u.Id == oidcUser.Id);
            Assert.False(lockedOidc.IsActive);
            Assert.NotEqual("stamp-oidc-1", lockedOidc.SecurityStamp);
        }

        await service.SetUserLockStateAsync(oidcUser.Id, locked: false, adminActor);
        await using (var db = new SqliteAppDbContext(options))
        {
            var unlockedOidc = await db.AppUsers.FirstAsync(u => u.Id == oidcUser.Id);
            Assert.True(unlockedOidc.IsActive);
        }

        // Clear brute-force lockout & lock/unlock local user
        await service.ClearBruteForceLockoutAsync(localUser.Id, adminActor);
        await using (var db = new SqliteAppDbContext(options))
        {
            var cleared = await db.AppUsers.FirstAsync(u => u.Id == localUser.Id);
            Assert.Null(cleared.LockoutEndUtc);
            Assert.Equal(0, cleared.FailedLoginAttempts);
        }

        // Reset local password rotates stamp and requires change on next login
        var resetOidc = await service.ResetLocalUserPasswordAsync(oidcUser.Id, "NewStrong!2026", adminActor);
        Assert.False(resetOidc.Success);

        var resetLocal = await service.ResetLocalUserPasswordAsync(localUser.Id, "NewStrong!2026", adminActor);
        Assert.True(resetLocal.Success);
        await using (var db = new SqliteAppDbContext(options))
        {
            var reset = await db.AppUsers.FirstAsync(u => u.Id == localUser.Id);
            Assert.True(reset.MustChangePassword);
            Assert.NotEqual("stamp-local-1", reset.SecurityStamp);
            var stampBeforeRevoke = reset.SecurityStamp;

            await service.RevokeUserSessionsAsync(localUser.Id, adminActor);
            await using var verifyDb = new SqliteAppDbContext(options);
            var afterRevoke = await verifyDb.AppUsers.FirstAsync(u => u.Id == localUser.Id);
            Assert.NotEqual(stampBeforeRevoke, afterRevoke.SecurityStamp);
            Assert.True(await verifyDb.AuditEvents.AnyAsync(a => a.EventType == AuditEventType.AccountLockedByAdmin));
            Assert.True(await verifyDb.AuditEvents.AnyAsync(a => a.EventType == AuditEventType.AccountUnlockedByAdmin));
            Assert.True(await verifyDb.AuditEvents.AnyAsync(a => a.EventType == AuditEventType.SessionsRevoked));
        }

        // Cannot lock the sole active admin
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SetUserLockStateAsync(admin.Id, locked: true, adminActor));
    }

    [Fact]
    public async Task AnonymizeUserAsync_ScrubsPiiAcrossUsersCommentsAndAuditEvents()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;
        var now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);

        var team = new Team { Id = Guid.NewGuid(), Name = "Ops", ShortCode = "OPS" };
        var admin = new AppUser { Id = Guid.NewGuid(), Username = "admin", DisplayName = "Admin", Role = UserRole.Admin, IsActive = true, CreatedAtUtc = now };
        var departing = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "jane.doe",
            DisplayName = "Jane Doe",
            Email = "jane.doe@corp.local",
            ExternalSubject = "https://idp|jane-1",
            PasswordHash = "hashed",
            TeamId = team.Id,
            Role = UserRole.TeamMember,
            IsLocalAccount = true,
            IsActive = true,
            SecurityStamp = "stamp-jane",
            CreatedAtUtc = now
        };
        var change = new ChangeRequest
        {
            Id = Guid.NewGuid(),
            Title = "Firewall change",
            SubmittingTeamId = team.Id,
            CreatedByUserId = departing.Id,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        var comment = new ChangeComment
        {
            Id = Guid.NewGuid(),
            ChangeRequestId = change.Id,
            AuthorUserId = departing.Id,
            AuthorDisplayName = "Jane Doe",
            AuthorTeamName = "Ops",
            Body = "Checked maintenance window.",
            CreatedAtUtc = now
        };
        var auditEv = new AuditEvent
        {
            Id = Guid.NewGuid(),
            ChangeRequestId = change.Id,
            EntityType = nameof(ChangeRequest),
            EntityId = change.Id,
            ActorUserId = departing.Id,
            ActorDisplayName = "Jane Doe",
            ActorTeamName = "Ops",
            EventType = AuditEventType.Created,
            Summary = "Change created",
            OccurredAtUtc = now
        };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.Add(team);
            db.AppUsers.AddRange(admin, departing);
            db.ChangeRequests.Add(change);
            db.ChangeComments.Add(comment);
            db.AuditEvents.Add(auditEv);
            await db.SaveChangesAsync();
        }

        var service = new UserAdminService(
            new TestFactory(options),
            new PasswordHasherService(),
            new PasswordPolicyValidator(),
            new AuditWriter(new MutableClock(now)));
        var adminActor = new CurrentUserInfo(admin.Id, admin.Username, admin.DisplayName, "", UserRole.Admin, null, string.Empty);

        // Cannot anonymize self
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.AnonymizeUserAsync(admin.Id, adminActor));

        await service.AnonymizeUserAsync(departing.Id, adminActor);

        await using var verifyDb = new SqliteAppDbContext(options);
        var scrubbed = await verifyDb.AppUsers.FirstAsync(u => u.Id == departing.Id);
        Assert.StartsWith(UserAdminService.AnonymizedUsernamePrefix, scrubbed.Username);
        Assert.StartsWith("Former User (", scrubbed.DisplayName);
        Assert.Equal(string.Empty, scrubbed.Email);
        Assert.Equal(string.Empty, scrubbed.ExternalSubject);
        Assert.Equal(string.Empty, scrubbed.PasswordHash);
        Assert.Null(scrubbed.TeamId);
        Assert.False(scrubbed.IsActive);

        var updatedComment = await verifyDb.ChangeComments.FirstAsync(c => c.Id == comment.Id);
        Assert.Equal(scrubbed.DisplayName, updatedComment.AuthorDisplayName);

        var updatedAudit = await verifyDb.AuditEvents.FirstAsync(a => a.Id == auditEv.Id);
        Assert.Equal(scrubbed.DisplayName, updatedAudit.ActorDisplayName);

        var anonEvent = await verifyDb.AuditEvents.FirstAsync(a => a.EventType == AuditEventType.UserAnonymized);
        Assert.DoesNotContain("Jane Doe", anonEvent.Summary);
        Assert.DoesNotContain("jane.doe", anonEvent.Summary);
    }

    [Fact]
    public async Task AuthLogRetentionService_PurgesOnlyExpiredAuthEvents_AndPreservesGovernanceAudit()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;
        var now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        var clock = new MutableClock(now);

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.AuditEvents.AddRange(
                new AuditEvent { EventType = AuditEventType.LoginSucceeded, OccurredAtUtc = now.AddDays(-120), EntityType = "AppUser", ActorDisplayName = "A", Summary = "old login" },
                new AuditEvent { EventType = AuditEventType.LoginFailed, OccurredAtUtc = now.AddDays(-100), EntityType = "AppUser", ActorDisplayName = "A", Summary = "old fail" },
                new AuditEvent { EventType = AuditEventType.LoginSucceeded, OccurredAtUtc = now.AddDays(-10), EntityType = "AppUser", ActorDisplayName = "A", Summary = "recent login" },
                new AuditEvent { EventType = AuditEventType.Approved, OccurredAtUtc = now.AddDays(-400), EntityType = "ChangeRequest", ActorDisplayName = "Mod", Summary = "old approval" },
                new AuditEvent { EventType = AuditEventType.RoleChanged, OccurredAtUtc = now.AddDays(-400), EntityType = "AppUser", ActorDisplayName = "Admin", Summary = "old role change" });
            await db.SaveChangesAsync();
        }

        var retention = new AuthLogRetentionService(new TestFactory(options), new AuditWriter(clock), clock);
        var deleted = await retention.PurgeExpiredAuthLogsAsync(90, isBackgroundJob: true);
        Assert.Equal(2, deleted);

        await using var verifyDb = new SqliteAppDbContext(options);
        Assert.True(await verifyDb.AuditEvents.AnyAsync(a => a.Summary == "recent login"));
        Assert.True(await verifyDb.AuditEvents.AnyAsync(a => a.Summary == "old approval"));
        Assert.True(await verifyDb.AuditEvents.AnyAsync(a => a.Summary == "old role change"));
        Assert.False(await verifyDb.AuditEvents.AnyAsync(a => a.Summary == "old login"));
        Assert.False(await verifyDb.AuditEvents.AnyAsync(a => a.Summary == "old fail"));
        Assert.True(await verifyDb.AuditEvents.AnyAsync(a => a.EventType == AuditEventType.AuthLogsPurged));
    }

    [Fact]
    public async Task ChangeQueryService_GetFeedChangesAsync_IncludesUpcomingEvenWithOver250OldChanges()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;
        var now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        var clock = new MutableClock(now);

        var team = new Team { Id = Guid.NewGuid(), Name = "Ops", ShortCode = "OPS" };
        var admin = new AppUser { Id = Guid.NewGuid(), Username = "admin", DisplayName = "Admin", Role = UserRole.Admin, CreatedAtUtc = now };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.Add(team);
            db.AppUsers.Add(admin);

            for (var i = 1; i <= 260; i++)
            {
                db.ChangeRequests.Add(new ChangeRequest
                {
                    Id = Guid.NewGuid(),
                    Title = $"Historical #{i}",
                    SubmittingTeamId = team.Id,
                    CreatedByUserId = admin.Id,
                    Status = ChangeStatus.Completed,
                    PlannedStartUtc = now.AddDays(-180).AddHours(i),
                    PlannedEndUtc = now.AddDays(-180).AddHours(i + 1),
                    CreatedAtUtc = now.AddDays(-180),
                    UpdatedAtUtc = now.AddDays(-180)
                });
            }

            db.ChangeRequests.Add(new ChangeRequest
            {
                Id = Guid.NewGuid(),
                Title = "Upcoming Maintenance Window",
                SubmittingTeamId = team.Id,
                CreatedByUserId = admin.Id,
                Status = ChangeStatus.Approved,
                PlannedStartUtc = now.AddDays(5),
                PlannedEndUtc = now.AddDays(5).AddHours(2),
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            });

            await db.SaveChangesAsync();
        }

        var query = new ChangeQueryService(new TestFactory(options), new ConflictDetector(new DependencyGraphResolver()), new UrlPatternMatcher(), clock);
        var feedItems = await query.GetFeedChangesAsync(null, null, null, downtimeOnly: false);

        Assert.Contains(feedItems, c => c.Title == "Upcoming Maintenance Window");
        Assert.DoesNotContain(feedItems, c => c.Title.StartsWith("Historical #"));
    }

    [Fact]
    public async Task BootstrapSetupToken_GatesLocalSetup_WhenConfigured()
    {
        const string setupToken = "Enterprise-Setup-Token-2026!";
        var fixture = new SlimCabApiFixture(
            initializeWithAdminAndData: false,
            extraConfig: new Dictionary<string, string?>
            {
                ["Security:BootstrapSetupToken"] = setupToken
            });

        await fixture.InitializeAsync();
        try
        {
            using var client = fixture.CreateNoRedirectClient();
            var (csrfToken, cookieHeader) = await fixture.FetchAntiforgeryTokenAsync(client, "/auth/setup");

            // Missing/wrong setup token -> rejected redirect back to /auth/setup
            using var badReq = new HttpRequestMessage(HttpMethod.Post, "/auth/local-setup")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = csrfToken,
                    ["setupToken"] = "wrong-token",
                    ["username"] = "firstadmin",
                    ["displayName"] = "First Admin",
                    ["email"] = "admin@corp.local",
                    ["password"] = "StrongPass!2026",
                    ["confirmPassword"] = "StrongPass!2026"
                })
            };
            badReq.Headers.Add("Cookie", cookieHeader);
            var badResp = await client.SendAsync(badReq);
            Assert.Equal(HttpStatusCode.Redirect, badResp.StatusCode);
            Assert.Contains("/auth/setup?error=", badResp.Headers.Location?.ToString() ?? string.Empty);

            // Valid setup token -> succeeds and redirects to /
            using var okReq = new HttpRequestMessage(HttpMethod.Post, "/auth/local-setup")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = csrfToken,
                    ["setupToken"] = setupToken,
                    ["username"] = "firstadmin",
                    ["displayName"] = "First Admin",
                    ["email"] = "admin@corp.local",
                    ["password"] = "StrongPass!2026",
                    ["confirmPassword"] = "StrongPass!2026"
                })
            };
            okReq.Headers.Add("Cookie", cookieHeader);
            var okResp = await client.SendAsync(okReq);
            Assert.Equal(HttpStatusCode.Redirect, okResp.StatusCode);
            Assert.Equal("/", okResp.Headers.Location?.ToString());
        }
        finally
        {
            await fixture.DisposeAsync();
        }
    }

    [Fact]
    public async Task CspFormAction_IncludesOidcAuthorityOrigin_WhenOidcConfigured()
    {
        var fixture = new SlimCabApiFixture(
            initializeWithAdminAndData: true,
            extraConfig: new Dictionary<string, string?>
            {
                ["Auth:Mode"] = "Hybrid",
                ["Auth:Oidc:Authority"] = "https://login.example.internal/tenant/v2.0",
                ["Auth:Oidc:ClientId"] = "slimcab-test"
            });

        await fixture.InitializeAsync();
        try
        {
            using var client = fixture.CreateNoRedirectClient();
            var resp = await client.GetAsync("/auth/login");
            var cspValues = resp.Headers.GetValues("Content-Security-Policy").ToList();
            Assert.Contains(cspValues, v => v.Contains("form-action 'self' https://login.example.internal", StringComparison.Ordinal));
        }
        finally
        {
            await fixture.DisposeAsync();
        }
    }

    [Fact]
    public async Task LocalLogin_DoesNotLeakLockoutStatus_AndReportsRejectInvalidDateRange()
    {
        var fixture = new SlimCabApiFixture(initializeWithAdminAndData: true);
        await fixture.InitializeAsync();
        try
        {
            using var client = fixture.CreateNoRedirectClient();
            var (csrf, cookieHeader) = await fixture.FetchAntiforgeryTokenAsync(client, "/auth/login");

            // First sign in as valid admin and verify inverted report date range returns 400
            using var validLoginReq = new HttpRequestMessage(HttpMethod.Post, "/auth/local-login")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = csrf,
                    ["username"] = SlimCabApiFixture.AdminUsername,
                    ["password"] = SlimCabApiFixture.AdminPassword,
                    ["returnUrl"] = "/"
                })
            };
            validLoginReq.Headers.Add("Cookie", cookieHeader);
            var validLoginResp = await client.SendAsync(validLoginReq);
            Assert.Equal(HttpStatusCode.Redirect, validLoginResp.StatusCode);
            Assert.Equal("/", validLoginResp.Headers.Location?.ToString());
            var authCookies = validLoginResp.Headers.GetValues("Set-Cookie").Select(c => c.Split(';', 2)[0]);
            var authCookieHeader = string.Join("; ", authCookies);

            using var badRangeReq = new HttpRequestMessage(HttpMethod.Get, "/api/reports/csv?from=2026-12-20&to=2026-12-01");
            badRangeReq.Headers.Add("Cookie", authCookieHeader);
            var badRange = await client.SendAsync(badRangeReq);
            Assert.Equal(HttpStatusCode.BadRequest, badRange.StatusCode);

            // Trigger 6 failed attempts (default MaxFailedLoginAttempts = 5) -> must always report error=invalid (never error=locked)
            for (var i = 0; i < 6; i++)
            {
                using var badLoginReq = new HttpRequestMessage(HttpMethod.Post, "/auth/local-login")
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["__RequestVerificationToken"] = csrf,
                        ["username"] = SlimCabApiFixture.AdminUsername,
                        ["password"] = "WrongPassword!123",
                        ["returnUrl"] = "/"
                    })
                };
                badLoginReq.Headers.Add("Cookie", cookieHeader);
                var resp = await client.SendAsync(badLoginReq);
                Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
                var loc = resp.Headers.Location?.ToString() ?? string.Empty;
                Assert.Contains("error=invalid", loc);
                Assert.DoesNotContain("error=locked", loc);
            }
        }
        finally
        {
            await fixture.DisposeAsync();
        }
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

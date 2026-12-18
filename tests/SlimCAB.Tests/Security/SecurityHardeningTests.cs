using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Admin;
using SlimCAB.Application.Features.CabMeeting;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;
using SlimCAB.Infrastructure.Auth;
using SlimCAB.Infrastructure.Exports;
using SlimCAB.Infrastructure.Persistence;
using SlimCAB.Infrastructure.Realtime;

namespace SlimCAB.Tests.Security;

public class SecurityHardeningTests
{
    [Theory]
    [InlineData("short", false)]
    [InlineData("alllowercase12!", false)]
    [InlineData("ALLUPPERCASE12!", false)]
    [InlineData("NoDigitsHere!!", false)]
    [InlineData("NoSpecialChars12", false)]
    [InlineData("StrongPass!2026", true)]
    public void PasswordPolicyValidator_EnforcesEnterpriseComplexity(string candidate, bool expectedValid)
    {
        var validator = new PasswordPolicyValidator();
        var (isValid, _) = validator.Validate(candidate);
        Assert.Equal(expectedValid, isValid);
    }

    [Fact]
    public async Task LocalAuthService_LocksOutAfterMaxAttempts_AndChangePasswordRotatesStamp()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        var now = new DateTime(2026, 12, 14, 10, 0, 0, DateTimeKind.Utc);
        var clock = new MutableClock(now);
        var hasher = new PasswordHasherService();

        var team = new Team { Id = Guid.NewGuid(), Name = "Sec", ShortCode = "SEC" };
        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "sec.admin",
            DisplayName = "Sec Admin",
            Email = "sec@example.internal",
            Role = UserRole.Admin,
            TeamId = team.Id,
            IsLocalAccount = true,
            MustChangePassword = true,
            SecurityStamp = "initial-stamp",
            IsActive = true,
            CreatedAtUtc = now
        };
        user.PasswordHash = hasher.HashPassword(user, "InitPass!2026");

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.Add(team);
            db.AppUsers.Add(user);
            await db.SaveChangesAsync();
        }

        var factory = new TestFactory(options);
        var secOpts = Options.Create(new SecurityOptions
        {
            MaxFailedLoginAttempts = 3,
            LockoutMinutes = 15
        });
        var authService = new LocalAuthService(
            factory,
            secOpts,
            new AuditWriter(clock),
            clock,
            new PasswordPolicyValidator());

        // 2 wrong attempts -> invalid, not locked yet
        Assert.False((await authService.AuthenticateWithDetailsAsync("sec.admin", "wrong1")).IsLockedOut);
        Assert.False((await authService.AuthenticateWithDetailsAsync("sec.admin", "wrong2")).IsLockedOut);

        // 3rd wrong attempt -> locked out
        var third = await authService.AuthenticateWithDetailsAsync("sec.admin", "wrong3");
        Assert.Null(third.Principal);
        Assert.True(third.IsLockedOut);

        // Even correct password is blocked while locked
        var whileLocked = await authService.AuthenticateWithDetailsAsync("sec.admin", "InitPass!2026");
        Assert.Null(whileLocked.Principal);
        Assert.True(whileLocked.IsLockedOut);

        // After 16 minutes, login succeeds and indicates MustChangePassword
        clock.UtcNow = now.AddMinutes(16);
        var success = await authService.AuthenticateWithDetailsAsync("sec.admin", "InitPass!2026");
        Assert.NotNull(success.Principal);
        Assert.True(success.MustChangePassword);

        // Change password rotates SecurityStamp and clears MustChangePassword
        var pwChange = await authService.ChangePasswordAsync(user.Id, "InitPass!2026", "NewStrong!2026");
        Assert.True(pwChange.Success);
        Assert.NotNull(pwChange.RefreshedPrincipal);

        await using var verifyDb = new SqliteAppDbContext(options);
        var updatedUser = await verifyDb.AppUsers.FirstAsync(u => u.Id == user.Id);
        Assert.False(updatedUser.MustChangePassword);
        Assert.NotEqual("initial-stamp", updatedUser.SecurityStamp);
        Assert.True(await verifyDb.AuditEvents.AnyAsync(a => a.EventType == AuditEventType.AccountLockedOut));
        Assert.True(await verifyDb.AuditEvents.AnyAsync(a => a.EventType == AuditEventType.PasswordChanged));
    }

    [Fact]
    public async Task CabMeetingService_EnforcesFourEyesPrinciple_WhenEnabled()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;

        var now = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        var clock = new MutableClock(now);
        var team = new Team { Id = Guid.NewGuid(), Name = "ERP", ShortCode = "ERP" };
        var creator = new AppUser { Id = Guid.NewGuid(), Username = "mod1", DisplayName = "Mod One", Role = UserRole.Moderator, TeamId = team.Id };
        var otherMod = new AppUser { Id = Guid.NewGuid(), Username = "mod2", DisplayName = "Mod Two", Role = UserRole.Moderator, TeamId = team.Id };
        var sys = new ManagedSystem { Id = Guid.NewGuid(), Name = "ERP", Code = "ERP", OwnerTeamId = team.Id };

        var change = new ChangeRequest
        {
            Id = Guid.NewGuid(),
            Title = "ERP Ledger Update",
            Summary = "Tax calculation patch",
            SubmittingTeamId = team.Id,
            Category = ChangeCategory.Normal,
            Status = ChangeStatus.Scheduled,
            PlannedStartUtc = now.AddDays(1),
            PlannedEndUtc = now.AddDays(1).AddHours(1),
            CreatedByUserId = creator.Id,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            AffectedSystems = [new ChangeAffectedSystem { ManagedSystemId = sys.Id }]
        };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.Add(team);
            db.AppUsers.AddRange(creator, otherMod);
            db.ManagedSystems.Add(sys);
            db.ChangeRequests.Add(change);
            await db.SaveChangesAsync();
        }

        var factory = new TestFactory(options);
        var auditWriter = new AuditWriter(clock);
        var queryService = new ChangeQueryService(factory, new ConflictDetector(new DependencyGraphResolver()), new UrlPatternMatcher(), clock);
        var meetingService = new CabMeetingService(
            factory,
            new CabAgendaBuilder(),
            queryService,
            auditWriter,
            new InMemoryMeetingSyncService(),
            clock,
            Options.Create(new SecurityOptions { EnforceFourEyesPrinciple = true }));

        var creatorActor = new CurrentUserInfo(creator.Id, creator.Username, creator.DisplayName, "", creator.Role, team.Id, team.Name);
        var otherActor = new CurrentUserInfo(otherMod.Id, otherMod.Username, otherMod.DisplayName, "", otherMod.Role, team.Id, team.Name);

        var meetingId = await meetingService.StartMeetingAsync(90, false, creatorActor);
        var meeting = await meetingService.GetMeetingByIdAsync(meetingId);
        Assert.NotNull(meeting);
        var item = Assert.Single(meeting.Items);

        // Self-approval by creator must be rejected
        var selfResult = await meetingService.RecordDecisionAsync(
            new RecordCabDecisionRequest(meetingId, item.Id, CabItemDecision.Approved, [], "", []),
            creatorActor);
        Assert.False(selfResult.Success);
        Assert.Contains("Four-eyes", selfResult.Error);

        // Approval by a second moderator must succeed
        var peerResult = await meetingService.RecordDecisionAsync(
            new RecordCabDecisionRequest(meetingId, item.Id, CabItemDecision.Approved, [], "", []),
            otherActor);
        Assert.True(peerResult.Success);
    }

    [Fact]
    public async Task LocalAuthService_InitializeFirstAdminAsync_CreatesFirstAdminAndBlocksSecondCall()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;
        var now = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);
        var clock = new MutableClock(now);

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.Add(new Team { Id = Guid.NewGuid(), Name = "General IT", ShortCode = "IT", IsActive = true });
            db.AppUsers.Add(new AppUser
            {
                Id = Guid.NewGuid(),
                Username = UserAdminService.SystemIntegrationUsername,
                DisplayName = "External Integration",
                Role = UserRole.Viewer,
                IsLocalAccount = false,
                IsActive = false,
                SecurityStamp = Guid.NewGuid().ToString("N"),
                CreatedAtUtc = now
            });
            await db.SaveChangesAsync();
        }

        var factory = new TestFactory(options);
        var authService = new LocalAuthService(
            factory,
            Options.Create(new SecurityOptions()),
            new AuditWriter(clock),
            clock,
            new PasswordPolicyValidator());

        Assert.True(await authService.NeedsInitializationAsync());

        var weak = await authService.InitializeFirstAdminAsync("firstadmin", "First Admin", "admin@corp.local", "weak");
        Assert.False(weak.Success);
        Assert.True(await authService.NeedsInitializationAsync());

        var created = await authService.InitializeFirstAdminAsync("firstadmin", "First Admin", "admin@corp.local", "StrongInit!2026");
        Assert.True(created.Success);
        Assert.NotNull(created.Principal);
        Assert.False(await authService.NeedsInitializationAsync());

        var second = await authService.InitializeFirstAdminAsync("secondadmin", "Second Admin", "admin2@corp.local", "StrongInit!2026");
        Assert.False(second.Success);

        await using var verifyDb = new SqliteAppDbContext(options);
        Assert.True(await verifyDb.AuditEvents.AnyAsync(a => a.EventType == AuditEventType.UserCreated));
        Assert.True(await verifyDb.AuditEvents.AnyAsync(a => a.EventType == AuditEventType.LoginSucceeded));
    }

    [Fact]
    public void ChangeStateMachine_CanTransition_EnforcesApprovalForNormalAndEmergency()
    {
        var sm = new ChangeStateMachine();
        Assert.False(sm.CanTransition(ChangeStatus.Scheduled, ChangeStatus.Completed, ChangeCategory.Normal));
        Assert.False(sm.CanTransition(ChangeStatus.Scheduled, ChangeStatus.Completed, ChangeCategory.Emergency));
        Assert.False(sm.CanTransition(ChangeStatus.Draft, ChangeStatus.Completed, ChangeCategory.Normal));
        Assert.False(sm.CanTransition(ChangeStatus.Draft, ChangeStatus.Completed, ChangeCategory.Standard));
        Assert.True(sm.CanTransition(ChangeStatus.Approved, ChangeStatus.Completed, ChangeCategory.Normal));
        Assert.True(sm.CanTransition(ChangeStatus.Approved, ChangeStatus.Completed, ChangeCategory.Emergency));
        Assert.True(sm.CanTransition(ChangeStatus.Scheduled, ChangeStatus.Completed, ChangeCategory.Standard));
    }

    [Theory]
    [InlineData("https://example.com/change/1", true)]
    [InlineData("http://intranet.local/ticket/42", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("data:text/html,<script>alert(1)</script>", false)]
    [InlineData("ftp://files.example.com/a", false)]
    [InlineData("/relative/path", false)]
    public void UrlSafetyValidator_RejectsUnsafeSchemesAndValidatesColors(string url, bool expected)
    {
        Assert.Equal(expected, UrlSafetyValidator.IsSafeHttpUrl(url));
        Assert.True(UrlSafetyValidator.IsValidHexColor("#3B82F6"));
        Assert.False(UrlSafetyValidator.IsValidHexColor("red;background:url(x)"));
        Assert.False(UrlSafetyValidator.IsValidHexColor("#12345"));
    }

    [Theory]
    [InlineData("=CMD|' /C calc'!A0", "\"'=CMD|' /C calc'!A0\"")]
    [InlineData("+1+1", "\"'+1+1\"")]
    [InlineData("-1+2", "\"'-1+2\"")]
    [InlineData("@SUM(1+1)", "\"'@SUM(1+1)\"")]
    [InlineData("  =1+1", "\"'  =1+1\"")]
    [InlineData("Normal text", "\"Normal text\"")]
    public void CsvAuditExporter_Escape_NeutralizesFormulaPrefixes(string input, string expected)
    {
        Assert.Equal(expected, CsvAuditExporter.Escape(input));
    }

    [Fact]
    public async Task UserAdminService_PreventsDeactivatingOrDemotingLastActiveAdmin()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;
        var now = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);
        var admin = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "sole.admin",
            DisplayName = "Sole Admin",
            Email = "admin@corp.local",
            Role = UserRole.Admin,
            IsLocalAccount = true,
            IsActive = true,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            CreatedAtUtc = now
        };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.AppUsers.Add(admin);
            await db.SaveChangesAsync();
        }

        var service = new UserAdminService(
            new TestFactory(options),
            new PasswordHasherService(),
            new PasswordPolicyValidator(),
            new AuditWriter(new MutableClock(now)));

        var actor = new CurrentUserInfo(admin.Id, admin.Username, admin.DisplayName, admin.Email, admin.Role, null, string.Empty);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UpdateUserAsync(new UpdateUserRequest(admin.Id, admin.DisplayName, admin.Email, UserRole.Admin, null, IsActive: false), actor));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.UpdateUserAsync(new UpdateUserRequest(admin.Id, admin.DisplayName, admin.Email, UserRole.Viewer, null, IsActive: true), actor));
    }

    [Fact]
    public async Task ViewerRole_CannotToggleDiscussion()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqliteAppDbContext>().UseSqlite(connection).Options;
        var now = new DateTime(2026, 12, 19, 10, 0, 0, DateTimeKind.Utc);
        var clock = new MutableClock(now);

        var team = new Team { Id = Guid.NewGuid(), Name = "Ops", ShortCode = "OPS" };
        var viewer = new AppUser
        {
            Id = Guid.NewGuid(),
            Username = "readonly.viewer",
            DisplayName = "Viewer",
            Role = UserRole.Viewer,
            TeamId = team.Id,
            IsActive = true,
            CreatedAtUtc = now
        };
        var change = new ChangeRequest
        {
            Id = Guid.NewGuid(),
            Title = "Test change",
            SubmittingTeamId = team.Id,
            CreatedByUserId = viewer.Id,
            Status = ChangeStatus.Scheduled,
            Category = ChangeCategory.Standard,
            DiscussionRequested = false,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        await using (var db = new SqliteAppDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Teams.Add(team);
            db.AppUsers.Add(viewer);
            db.ChangeRequests.Add(change);
            await db.SaveChangesAsync();
        }

        var factory = new TestFactory(options);
        var auditWriter = new AuditWriter(clock);
        var queryService = new ChangeQueryService(factory, new ConflictDetector(new DependencyGraphResolver()), new UrlPatternMatcher(), clock);
        var commandService = new ChangeCommandService(
            factory,
            queryService,
            new ChangeStateMachine(),
            auditWriter,
            clock,
            Options.Create(new ChangeSchedulingOptions()));
        var meetingService = new CabMeetingService(
            factory,
            new CabAgendaBuilder(),
            queryService,
            auditWriter,
            new InMemoryMeetingSyncService(),
            clock,
            Options.Create(new SecurityOptions()));

        var viewerActor = new CurrentUserInfo(viewer.Id, viewer.Username, viewer.DisplayName, "", UserRole.Viewer, team.Id, team.Name);

        Assert.False(await commandService.ToggleDiscussionRequestedAsync(change.Id, viewerActor));
        await meetingService.ToggleDiscussionLiveAsync(Guid.NewGuid(), change.Id, viewerActor);

        await using var verifyDb = new SqliteAppDbContext(options);
        var persisted = await verifyDb.ChangeRequests.FirstAsync(c => c.Id == change.Id);
        Assert.False(persisted.DiscussionRequested);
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

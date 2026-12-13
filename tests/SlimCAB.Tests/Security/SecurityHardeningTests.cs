using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.CabMeeting;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;
using SlimCAB.Infrastructure.Auth;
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

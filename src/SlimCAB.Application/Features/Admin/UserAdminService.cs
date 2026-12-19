using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;

namespace SlimCAB.Application.Features.Admin;

public interface IPasswordHasherService
{
    string HashPassword(AppUser user, string password);
}

public sealed record AppUserDto(
    Guid Id,
    string Username,
    string DisplayName,
    string Email,
    UserRole Role,
    Guid? TeamId,
    string TeamName,
    bool IsLocalAccount,
    bool IsActive,
    DateTime? LockoutEndUtc = null,
    int FailedLoginAttempts = 0,
    bool MustChangePassword = false,
    bool IsAnonymized = false);

public sealed record CreateLocalUserRequest(
    string Username,
    string DisplayName,
    string Email,
    UserRole Role,
    Guid? TeamId,
    string Password);

public sealed record UpdateUserRequest(
    Guid UserId,
    string DisplayName,
    string Email,
    UserRole Role,
    Guid? TeamId,
    bool IsActive);

public sealed record SecurityAuditEntryDto(
    Guid Id,
    DateTime OccurredAtUtc,
    string ActorDisplayName,
    AuditEventType EventType,
    string EntityType,
    string Summary);

/// <summary>
/// Provides administrative management of users, roles, and team assignments with security audit logging.
/// </summary>
public sealed class UserAdminService
{
    private readonly IAppDbContextFactory _dbFactory;
    private readonly IPasswordHasherService _passwordHasher;
    private readonly PasswordPolicyValidator _passwordValidator;
    private readonly IAuditWriter _auditWriter;

    public UserAdminService(
        IAppDbContextFactory dbFactory,
        IPasswordHasherService passwordHasher,
        PasswordPolicyValidator passwordValidator,
        IAuditWriter auditWriter)
    {
        _dbFactory = dbFactory;
        _passwordHasher = passwordHasher;
        _passwordValidator = passwordValidator;
        _auditWriter = auditWriter;
    }

    public const string SystemIntegrationUsername = "system-integration";
    public const string AnonymizedUsernamePrefix = "anonymized-";

    public static bool IsAnonymizedUsername(string? username)
        => !string.IsNullOrEmpty(username) && username.StartsWith(AnonymizedUsernamePrefix, StringComparison.Ordinal);

    public async Task<IReadOnlyList<AppUserDto>> GetUsersAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.AppUsers.AsNoTracking()
            .Where(u => u.Username != SystemIntegrationUsername)
            .Include(u => u.Team)
            .OrderBy(u => u.DisplayName)
            .Select(u => new AppUserDto(
                u.Id,
                u.Username,
                u.DisplayName,
                u.Email,
                u.Role,
                u.TeamId,
                u.Team != null ? u.Team.Name : string.Empty,
                u.IsLocalAccount,
                u.IsActive,
                u.LockoutEndUtc,
                u.FailedLoginAttempts,
                u.MustChangePassword,
                u.Username.StartsWith(AnonymizedUsernamePrefix)))
            .ToListAsync(ct);
    }

    public async Task<(bool Success, string? Error)> CreateLocalUserAsync(
        CreateLocalUserRequest request,
        CurrentUserInfo? actor = null,
        CancellationToken ct = default)
    {
        if (actor is null || actor.Role < UserRole.Admin)
        {
            return (false, "Administrator privileges are required to create users.");
        }

        var (validPassword, errors) = _passwordValidator.Validate(request.Password);
        if (!validPassword)
        {
            return (false, string.Join(" ", errors));
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var normalized = request.Username.Trim();
        if (await db.AppUsers.AnyAsync(u => u.Username == normalized, ct))
        {
            return (false, "A user with this username already exists.");
        }

        var user = new AppUser
        {
            Username = normalized,
            DisplayName = request.DisplayName.Trim(),
            Email = request.Email.Trim(),
            Role = request.Role,
            TeamId = request.TeamId,
            IsLocalAccount = true,
            MustChangePassword = true,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        user.PasswordHash = _passwordHasher.HashPassword(user, request.Password);
        db.AppUsers.Add(user);

        _auditWriter.Record(db, AuditEventType.UserCreated, nameof(AppUser), user.Id, actor,
            $"Created local user '{user.Username}' with role {user.Role}");

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task UpdateUserAsync(
        UpdateUserRequest request,
        CurrentUserInfo? actor = null,
        CancellationToken ct = default)
    {
        if (actor is null || actor.Role < UserRole.Admin)
        {
            throw new UnauthorizedAccessException("Administrator privileges are required to update users.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Id == request.UserId, ct);
        if (user is null || string.Equals(user.Username, SystemIntegrationUsername, StringComparison.OrdinalIgnoreCase)) return;

        if (IsAnonymizedUsername(user.Username))
        {
            throw new InvalidOperationException("Anonymized users cannot be modified.");
        }

        var previousRole = user.Role;
        var previousActive = user.IsActive;

        if (previousRole == UserRole.Admin && previousActive && (!request.IsActive || request.Role != UserRole.Admin))
        {
            var otherActiveAdmins = await db.AppUsers.AnyAsync(
                u => u.Id != user.Id && u.Role == UserRole.Admin && u.IsActive,
                ct);
            if (!otherActiveAdmins)
            {
                throw new InvalidOperationException("Cannot deactivate or demote the last active administrator.");
            }
        }

        user.DisplayName = request.DisplayName.Trim();
        user.Email = request.Email.Trim();
        user.Role = request.Role;
        user.TeamId = request.TeamId;
        user.IsActive = request.IsActive;

        if (previousRole != request.Role || previousActive != request.IsActive)
        {
            user.SecurityStamp = Guid.NewGuid().ToString("N");
        }

        var eventType = previousRole != request.Role
            ? AuditEventType.RoleChanged
            : previousActive != request.IsActive
                ? (request.IsActive ? AuditEventType.AccountUnlockedByAdmin : AuditEventType.AccountLockedByAdmin)
                : AuditEventType.UserUpdated;

        _auditWriter.Record(db, eventType, nameof(AppUser), user.Id, actor,
            $"Updated user '{user.Username}' (Role: {user.Role}, Active: {user.IsActive})");

        await db.SaveChangesAsync(ct);
    }

    public async Task SetUserLockStateAsync(
        Guid userId,
        bool locked,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor is null || actor.Role < UserRole.Admin)
        {
            throw new UnauthorizedAccessException("Administrator privileges are required to lock or unlock users.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || string.Equals(user.Username, SystemIntegrationUsername, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("User account not found.");
        }

        if (IsAnonymizedUsername(user.Username))
        {
            throw new InvalidOperationException("Anonymized users cannot be locked or unlocked.");
        }

        if (locked)
        {
            if (user.Role == UserRole.Admin && user.IsActive)
            {
                var otherActiveAdmins = await db.AppUsers.AnyAsync(
                    u => u.Id != user.Id && u.Role == UserRole.Admin && u.IsActive,
                    ct);
                if (!otherActiveAdmins)
                {
                    throw new InvalidOperationException("Cannot lock the last active administrator.");
                }
            }

            user.IsActive = false;
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            _auditWriter.Record(db, AuditEventType.AccountLockedByAdmin, nameof(AppUser), user.Id, actor,
                $"Administrator locked {(user.IsLocalAccount ? "local" : "SSO")} account '{user.Username}' and rotated security stamp");
        }
        else
        {
            user.IsActive = true;
            user.LockoutEndUtc = null;
            user.FailedLoginAttempts = 0;
            _auditWriter.Record(db, AuditEventType.AccountUnlockedByAdmin, nameof(AppUser), user.Id, actor,
                $"Administrator unlocked {(user.IsLocalAccount ? "local" : "SSO")} account '{user.Username}'");
        }

        await db.SaveChangesAsync(ct);
    }

    public async Task ClearBruteForceLockoutAsync(
        Guid userId,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor is null || actor.Role < UserRole.Admin)
        {
            throw new UnauthorizedAccessException("Administrator privileges are required to clear account lockouts.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || string.Equals(user.Username, SystemIntegrationUsername, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("User account not found.");
        }

        user.LockoutEndUtc = null;
        user.FailedLoginAttempts = 0;
        _auditWriter.Record(db, AuditEventType.AccountUnlockedByAdmin, nameof(AppUser), user.Id, actor,
            $"Cleared temporary brute-force lockout for user '{user.Username}'");

        await db.SaveChangesAsync(ct);
    }

    public async Task<(bool Success, string? Error)> ResetLocalUserPasswordAsync(
        Guid userId,
        string newTemporaryPassword,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor is null || actor.Role < UserRole.Admin)
        {
            return (false, "Administrator privileges are required to reset user passwords.");
        }

        var (validPassword, errors) = _passwordValidator.Validate(newTemporaryPassword);
        if (!validPassword)
        {
            return (false, string.Join(" ", errors));
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || string.Equals(user.Username, SystemIntegrationUsername, StringComparison.OrdinalIgnoreCase))
        {
            return (false, "User account not found.");
        }

        if (!user.IsLocalAccount)
        {
            return (false, "Passwords for SSO (OIDC) accounts are managed by the Identity Provider.");
        }

        if (IsAnonymizedUsername(user.Username))
        {
            return (false, "Cannot reset password for an anonymized account.");
        }

        user.PasswordHash = _passwordHasher.HashPassword(user, newTemporaryPassword);
        user.MustChangePassword = true;
        user.LockoutEndUtc = null;
        user.FailedLoginAttempts = 0;
        user.SecurityStamp = Guid.NewGuid().ToString("N");

        _auditWriter.Record(db, AuditEventType.PasswordChanged, nameof(AppUser), user.Id, actor,
            $"Administrator reset password for local user '{user.Username}' (change required on next login)");

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task RevokeUserSessionsAsync(
        Guid userId,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor is null || actor.Role < UserRole.Admin)
        {
            throw new UnauthorizedAccessException("Administrator privileges are required to revoke user sessions.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || string.Equals(user.Username, SystemIntegrationUsername, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("User account not found.");
        }

        user.SecurityStamp = Guid.NewGuid().ToString("N");
        _auditWriter.Record(db, AuditEventType.SessionsRevoked, nameof(AppUser), user.Id, actor,
            $"Revoked all active sessions for {(user.IsLocalAccount ? "local" : "SSO")} user '{user.Username}'");

        await db.SaveChangesAsync(ct);
    }

    public async Task AnonymizeUserAsync(
        Guid userId,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor is null || actor.Role < UserRole.Admin)
        {
            throw new UnauthorizedAccessException("Administrator privileges are required to anonymize users.");
        }

        if (userId == actor.UserId)
        {
            throw new InvalidOperationException("You cannot anonymize your own account.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || string.Equals(user.Username, SystemIntegrationUsername, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("User account not found.");
        }

        if (IsAnonymizedUsername(user.Username))
        {
            return;
        }

        if (user.Role == UserRole.Admin && user.IsActive)
        {
            var otherActiveAdmins = await db.AppUsers.AnyAsync(
                u => u.Id != user.Id && u.Role == UserRole.Admin && u.IsActive,
                ct);
            if (!otherActiveAdmins)
            {
                throw new InvalidOperationException("Cannot anonymize the last active administrator.");
            }
        }

        var tag = user.Id.ToString("N")[..8];
        var anonymizedDisplay = $"Former User ({tag})";

        user.Username = $"{AnonymizedUsernamePrefix}{tag}";
        user.DisplayName = anonymizedDisplay;
        user.Email = string.Empty;
        user.ExternalSubject = string.Empty;
        user.PasswordHash = string.Empty;
        user.MustChangePassword = false;
        user.IsActive = false;
        user.TeamId = null;
        user.LockoutEndUtc = null;
        user.FailedLoginAttempts = 0;
        user.SecurityStamp = Guid.NewGuid().ToString("N");

        var auditRows = await db.AuditEvents.Where(a => a.ActorUserId == userId).ToListAsync(ct);
        foreach (var ev in auditRows)
        {
            ev.ActorDisplayName = anonymizedDisplay;
        }

        var commentRows = await db.ChangeComments.Where(c => c.AuthorUserId == userId).ToListAsync(ct);
        foreach (var cm in commentRows)
        {
            cm.AuthorDisplayName = anonymizedDisplay;
        }

        _auditWriter.Record(db, AuditEventType.UserAnonymized, nameof(AppUser), user.Id, actor,
            $"User account anonymized under GDPR Art. 17 as '{anonymizedDisplay}'");

        await db.SaveChangesAsync(ct);
    }
}

/// <summary>
/// Queries recent security, authentication, admin, and export audit events.
/// </summary>
public sealed class SecurityAuditQueryService
{
    private static readonly AuditEventType[] SecurityEventTypes =
    [
        AuditEventType.LoginSucceeded,
        AuditEventType.LoginFailed,
        AuditEventType.AccountLockedOut,
        AuditEventType.AccountLockedByAdmin,
        AuditEventType.AccountUnlockedByAdmin,
        AuditEventType.Logout,
        AuditEventType.PasswordChanged,
        AuditEventType.SessionsRevoked,
        AuditEventType.UserCreated,
        AuditEventType.UserUpdated,
        AuditEventType.UserAnonymized,
        AuditEventType.RoleChanged,
        AuditEventType.AuthLogsPurged,
        AuditEventType.ReportExported,
        AuditEventType.CatalogUpdated,
        AuditEventType.FreezeWindowUpdated,
        AuditEventType.IntegrationUpdated
    ];

    private readonly IAppDbContextFactory _dbFactory;

    public SecurityAuditQueryService(IAppDbContextFactory dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<IReadOnlyList<SecurityAuditEntryDto>> GetRecentAsync(int limit = 50, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.AuditEvents.AsNoTracking()
            .Where(a => SecurityEventTypes.Contains(a.EventType))
            .OrderByDescending(a => a.OccurredAtUtc)
            .Take(limit)
            .Select(a => new SecurityAuditEntryDto(
                a.Id,
                a.OccurredAtUtc,
                a.ActorDisplayName,
                a.EventType,
                a.EntityType,
                a.Summary))
            .ToListAsync(ct);
    }
}

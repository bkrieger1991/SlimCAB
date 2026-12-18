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
    bool IsActive);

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
                u.IsActive))
            .ToListAsync(ct);
    }

    public async Task<(bool Success, string? Error)> CreateLocalUserAsync(
        CreateLocalUserRequest request,
        CurrentUserInfo? actor = null,
        CancellationToken ct = default)
    {
        if (actor is not null && actor.Role < UserRole.Admin)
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

        if (actor is not null)
        {
            _auditWriter.Record(db, AuditEventType.UserCreated, nameof(AppUser), user.Id, actor,
                $"Created local user '{user.Username}' with role {user.Role}");
        }

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task UpdateUserAsync(
        UpdateUserRequest request,
        CurrentUserInfo? actor = null,
        CancellationToken ct = default)
    {
        if (actor is not null && actor.Role < UserRole.Admin)
        {
            throw new UnauthorizedAccessException("Administrator privileges are required to update users.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Id == request.UserId, ct);
        if (user is null || string.Equals(user.Username, SystemIntegrationUsername, StringComparison.OrdinalIgnoreCase)) return;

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

        if (actor is not null)
        {
            var eventType = previousRole != request.Role ? AuditEventType.RoleChanged : AuditEventType.UserUpdated;
            _auditWriter.Record(db, eventType, nameof(AppUser), user.Id, actor,
                $"Updated user '{user.Username}' (Role: {user.Role}, Active: {user.IsActive})");
        }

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
        AuditEventType.Logout,
        AuditEventType.PasswordChanged,
        AuditEventType.UserCreated,
        AuditEventType.UserUpdated,
        AuditEventType.RoleChanged,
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

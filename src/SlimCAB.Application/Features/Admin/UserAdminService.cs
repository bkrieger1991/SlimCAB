using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;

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

/// <summary>
/// Provides administrative management of users, roles, and team assignments.
/// </summary>
public sealed class UserAdminService
{
    private readonly IAppDbContextFactory _dbFactory;
    private readonly IPasswordHasherService _passwordHasher;

    public UserAdminService(IAppDbContextFactory dbFactory, IPasswordHasherService passwordHasher)
    {
        _dbFactory = dbFactory;
        _passwordHasher = passwordHasher;
    }

    public async Task<IReadOnlyList<AppUserDto>> GetUsersAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.AppUsers.AsNoTracking()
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

    public async Task<(bool Success, string? Error)> CreateLocalUserAsync(CreateLocalUserRequest request, CancellationToken ct = default)
    {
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
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        user.PasswordHash = _passwordHasher.HashPassword(user, request.Password);
        db.AppUsers.Add(user);
        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task UpdateUserAsync(UpdateUserRequest request, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var user = await db.AppUsers.FirstOrDefaultAsync(u => u.Id == request.UserId, ct);
        if (user is null) return;

        user.DisplayName = request.DisplayName.Trim();
        user.Email = request.Email.Trim();
        user.Role = request.Role;
        user.TeamId = request.TeamId;
        user.IsActive = request.IsActive;
        await db.SaveChangesAsync(ct);
    }
}

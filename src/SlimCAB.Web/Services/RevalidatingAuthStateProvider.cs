using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Common;
using SlimCAB.Infrastructure.Auth;
using SlimCAB.Infrastructure.Persistence;

namespace SlimCAB.Web.Services;

/// <summary>
/// Periodically revalidates active Blazor InteractiveServer SignalR circuits against the database
/// so deactivated users, role changes, and rotated security stamps take effect promptly.
/// </summary>
public sealed class RevalidatingSlimCabAuthStateProvider : RevalidatingServerAuthenticationStateProvider
{
    private readonly IServiceScopeFactory _scopeFactory;

    public RevalidatingSlimCabAuthStateProvider(
        ILoggerFactory loggerFactory,
        IServiceScopeFactory scopeFactory)
        : base(loggerFactory)
    {
        _scopeFactory = scopeFactory;
    }

    protected override TimeSpan RevalidationInterval => TimeSpan.FromMinutes(2);

    protected override async Task<bool> ValidateAuthenticationStateAsync(
        AuthenticationState authenticationState,
        CancellationToken cancellationToken)
    {
        var user = authenticationState.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        var userIdRaw = user.FindFirstValue(SlimCabClaimTypes.UserId)
            ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        var claimStamp = user.FindFirstValue(SlimCabClaimTypes.SecurityStamp);
        var claimRole = user.FindFirstValue(ClaimTypes.Role);

        if (!Guid.TryParse(userIdRaw, out var userId) || string.IsNullOrWhiteSpace(claimStamp))
        {
            return false;
        }

        await using var scope = _scopeFactory.CreateAsyncScope();
        var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var userState = await db.AppUsers.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.IsActive, u.SecurityStamp, u.Role })
            .FirstOrDefaultAsync(cancellationToken);

        var secOpts = scope.ServiceProvider.GetRequiredService<IOptions<SecurityOptions>>().Value;
        if (secOpts.AbsoluteSessionTimeoutMinutes > 0)
        {
            var issuedRaw = user.FindFirstValue(SlimCabClaimTypes.IssuedAtUtc);
            if (!long.TryParse(issuedRaw, out var issuedUnix)
                || DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(issuedUnix)
                    > TimeSpan.FromMinutes(secOpts.AbsoluteSessionTimeoutMinutes))
            {
                return false;
            }
        }

        return userState is not null
            && userState.IsActive
            && string.Equals(userState.SecurityStamp, claimStamp, StringComparison.Ordinal)
            && string.Equals(userState.Role.ToString(), claimRole, StringComparison.Ordinal);
    }
}

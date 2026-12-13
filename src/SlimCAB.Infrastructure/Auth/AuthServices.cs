using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Admin;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Infrastructure.Persistence;

namespace SlimCAB.Infrastructure.Auth;

/// <summary>
/// Custom claim names issued by SlimCAB after local or OIDC sign-in.
/// </summary>
public static class SlimCabClaimTypes
{
    public const string UserId = "slimcab:user_id";
    public const string TeamId = "slimcab:team_id";
    public const string TeamName = "slimcab:team_name";
}

/// <summary>
/// Authorization policy names used across pages and HTTP endpoints.
/// </summary>
public static class AuthPolicies
{
    public const string Viewer = "RequireViewer";
    public const string TeamMember = "RequireTeamMember";
    public const string Moderator = "RequireModerator";
    public const string Admin = "RequireAdmin";
}

/// <summary>
/// Hashes local user passwords via ASP.NET Core Identity's salted PBKDF2 hasher.
/// </summary>
public sealed class PasswordHasherService : IPasswordHasherService
{
    private readonly PasswordHasher<AppUser> _hasher = new();

    public string HashPassword(AppUser user, string password)
        => _hasher.HashPassword(user, password);
}

/// <summary>
/// Validates local user credentials using salted password hashing.
/// </summary>
public sealed class LocalAuthService
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;
    private readonly PasswordHasher<AppUser> _hasher = new();

    public LocalAuthService(IDbContextFactory<AppDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
    }

    public async Task<ClaimsPrincipal?> AuthenticateAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return null;
        }

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var normalized = username.Trim();
        var user = await db.AppUsers
            .Include(u => u.Team)
            .FirstOrDefaultAsync(u => u.Username == normalized && u.IsLocalAccount && u.IsActive, cancellationToken);

        if (user is null || string.IsNullOrWhiteSpace(user.PasswordHash))
        {
            return null;
        }

        var result = _hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (result == PasswordVerificationResult.Failed)
        {
            return null;
        }

        return BuildPrincipal(user, CookieAuthenticationDefaults.AuthenticationScheme);
    }

    public static ClaimsPrincipal BuildPrincipal(AppUser user, string authenticationType)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(SlimCabClaimTypes.UserId, user.Id.ToString()),
            new(ClaimTypes.Name, user.DisplayName),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role.ToString()),
            new(SlimCabClaimTypes.TeamId, user.TeamId?.ToString() ?? string.Empty),
            new(SlimCabClaimTypes.TeamName, user.Team?.Name ?? string.Empty)
        };

        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType));
    }
}

/// <summary>
/// Resolves the current authenticated user for both HTTP requests and Blazor InteractiveServer circuits.
/// </summary>
public sealed class CurrentUserAccessor : ICurrentUserAccessor
{
    private readonly AuthenticationStateProvider _authStateProvider;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IDbContextFactory<AppDbContext> _dbFactory;

    public CurrentUserAccessor(
        AuthenticationStateProvider authStateProvider,
        IHttpContextAccessor httpContextAccessor,
        IDbContextFactory<AppDbContext> dbFactory)
    {
        _authStateProvider = authStateProvider;
        _httpContextAccessor = httpContextAccessor;
        _dbFactory = dbFactory;
    }

    public async Task<CurrentUserInfo?> GetCurrentUserAsync(CancellationToken cancellationToken = default)
    {
        ClaimsPrincipal? principal = _httpContextAccessor.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true)
        {
            try
            {
                var authState = await _authStateProvider.GetAuthenticationStateAsync();
                principal = authState.User;
            }
            catch
            {
                return null;
            }
        }

        if (principal?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var userIdRaw = principal.FindFirstValue(SlimCabClaimTypes.UserId)
            ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdRaw, out var userId))
        {
            return null;
        }

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var user = await db.AppUsers
            .AsNoTracking()
            .Include(u => u.Team)
            .FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, cancellationToken);

        if (user is null)
        {
            return null;
        }

        return new CurrentUserInfo(
            user.Id,
            user.Username,
            user.DisplayName,
            user.Email,
            user.Role,
            user.TeamId,
            user.Team?.Name ?? string.Empty);
    }
}

/// <summary>
/// Registers cookie and standard OpenID Connect authentication plus role policies.
/// </summary>
public static class AuthRegistrationExtensions
{
    public static IServiceCollection AddSlimCabAuth(this IServiceCollection services, IConfiguration configuration)
    {
        var authOptions = configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();
        var useOidc = (string.Equals(authOptions.Mode, "Oidc", StringComparison.OrdinalIgnoreCase)
            || string.Equals(authOptions.Mode, "Hybrid", StringComparison.OrdinalIgnoreCase))
            && !string.IsNullOrWhiteSpace(authOptions.Oidc.Authority)
            && !string.IsNullOrWhiteSpace(authOptions.Oidc.ClientId);

        var authBuilder = services.AddAuthentication(options =>
        {
            options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = useOidc && string.Equals(authOptions.Mode, "Oidc", StringComparison.OrdinalIgnoreCase)
                ? OpenIdConnectDefaults.AuthenticationScheme
                : CookieAuthenticationDefaults.AuthenticationScheme;
        })
        .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options =>
        {
            options.LoginPath = "/auth/login";
            options.AccessDeniedPath = "/auth/access-denied";
            options.ExpireTimeSpan = TimeSpan.FromHours(12);
            options.SlidingExpiration = true;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
        });

        if (useOidc)
        {
            authBuilder.AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, options =>
            {
                options.Authority = authOptions.Oidc.Authority;
                options.ClientId = authOptions.Oidc.ClientId;
                options.ClientSecret = authOptions.Oidc.ClientSecret;
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.UsePkce = true;
                options.SaveTokens = false;
                options.GetClaimsFromUserInfoEndpoint = true;
                options.MapInboundClaims = false;

                options.Scope.Clear();
                foreach (var scope in authOptions.Oidc.Scopes)
                {
                    options.Scope.Add(scope);
                }

                options.Events = new OpenIdConnectEvents
                {
                    OnTokenValidated = async context =>
                    {
                        if (context.Principal is null)
                        {
                            return;
                        }

                        var settings = context.HttpContext.RequestServices
                            .GetRequiredService<IOptions<AuthOptions>>().Value.Oidc;
                        var dbFactory = context.HttpContext.RequestServices
                            .GetRequiredService<IDbContextFactory<AppDbContext>>();

                        var subject = context.Principal.FindFirstValue("sub")
                            ?? context.Principal.FindFirstValue(ClaimTypes.NameIdentifier)
                            ?? string.Empty;
                        var displayName = context.Principal.FindFirstValue(settings.NameClaimType)
                            ?? context.Principal.FindFirstValue("preferred_username")
                            ?? "User";
                        var email = context.Principal.FindFirstValue(settings.EmailClaimType) ?? string.Empty;
                        var username = context.Principal.FindFirstValue("preferred_username")
                            ?? (!string.IsNullOrWhiteSpace(email) ? email : subject);

                        var role = ResolveHighestRole(context.Principal, settings);
                        var teamClaim = context.Principal.FindFirstValue(settings.TeamClaimType);

                        await using var db = await dbFactory.CreateDbContextAsync(context.HttpContext.RequestAborted);
                        var user = await db.AppUsers
                            .Include(u => u.Team)
                            .FirstOrDefaultAsync(u => u.ExternalSubject == subject && !u.IsLocalAccount);

                        Guid? resolvedTeamId = user?.TeamId;
                        if (!string.IsNullOrWhiteSpace(teamClaim))
                        {
                            var matchedTeam = await db.Teams
                                .FirstOrDefaultAsync(t => t.IsActive && (t.Name == teamClaim || t.ShortCode == teamClaim));
                            if (matchedTeam is not null)
                            {
                                resolvedTeamId = matchedTeam.Id;
                            }
                        }

                        resolvedTeamId ??= await db.Teams
                            .Where(t => t.IsActive)
                            .Select(t => (Guid?)t.Id)
                            .FirstOrDefaultAsync();

                        if (user is null)
                        {
                            user = new AppUser
                            {
                                ExternalSubject = subject,
                                Username = username,
                                DisplayName = displayName,
                                Email = email,
                                Role = role,
                                TeamId = resolvedTeamId,
                                IsLocalAccount = false,
                                IsActive = true,
                                CreatedAtUtc = DateTime.UtcNow
                            };
                            db.AppUsers.Add(user);
                        }
                        else
                        {
                            user.DisplayName = displayName;
                            user.Email = email;
                            if (settings.GroupToRoleMapping.Count > 0)
                            {
                                user.Role = role;
                            }
                            if (resolvedTeamId.HasValue && user.TeamId is null)
                            {
                                user.TeamId = resolvedTeamId;
                            }
                        }

                        await db.SaveChangesAsync(context.HttpContext.RequestAborted);

                        user = await db.AppUsers.Include(u => u.Team).FirstAsync(u => u.Id == user.Id);
                        context.Principal = LocalAuthService.BuildPrincipal(user, OpenIdConnectDefaults.AuthenticationScheme);
                    }
                };
            });
        }

        services.AddAuthorization(options =>
        {
            options.AddPolicy(AuthPolicies.Viewer, p => p.RequireRole(
                nameof(UserRole.Viewer), nameof(UserRole.TeamMember), nameof(UserRole.Moderator), nameof(UserRole.Admin)));
            options.AddPolicy(AuthPolicies.TeamMember, p => p.RequireRole(
                nameof(UserRole.TeamMember), nameof(UserRole.Moderator), nameof(UserRole.Admin)));
            options.AddPolicy(AuthPolicies.Moderator, p => p.RequireRole(
                nameof(UserRole.Moderator), nameof(UserRole.Admin)));
            options.AddPolicy(AuthPolicies.Admin, p => p.RequireRole(
                nameof(UserRole.Admin)));
        });

        services.AddCascadingAuthenticationState();
        services.AddHttpContextAccessor();
        services.AddScoped<LocalAuthService>();
        services.AddScoped<ICurrentUserAccessor, CurrentUserAccessor>();

        return services;
    }

    private static UserRole ResolveHighestRole(ClaimsPrincipal principal, OidcSettings settings)
    {
        var roleClaims = principal.FindAll(settings.RoleClaimType)
            .Select(c => c.Value)
            .ToList();

        UserRole? best = null;
        foreach (var claimVal in roleClaims)
        {
            if (settings.GroupToRoleMapping.TryGetValue(claimVal, out var mapped)
                && (best is null || mapped > best.Value))
            {
                best = mapped;
            }
        }

        return best ?? settings.DefaultRole;
    }
}

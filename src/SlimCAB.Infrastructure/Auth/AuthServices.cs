using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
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
using SlimCAB.Domain.Services;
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
    public const string SecurityStamp = "slimcab:security_stamp";
    public const string MustChangePassword = "slimcab:must_change_password";
    public const string IssuedAtUtc = "slimcab:issued_at_utc";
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

public sealed record LocalAuthResult(
    ClaimsPrincipal? Principal,
    bool IsLockedOut,
    bool MustChangePassword,
    string? Error);

public sealed record ChangePasswordResult(
    bool Success,
    ClaimsPrincipal? RefreshedPrincipal,
    IReadOnlyList<string> Errors);

/// <summary>
/// Validates local user credentials with brute-force lockout, password policy, and security audit logging.
/// </summary>
public sealed class LocalAuthService
{
    internal static readonly SemaphoreSlim InitAdminLock = new(1, 1);

    private readonly IDbContextFactory<AppDbContext> _dbFactory;
    private readonly IOptions<SecurityOptions> _securityOptions;
    private readonly IAuditWriter _auditWriter;
    private readonly IDateTimeProvider _clock;
    private readonly PasswordPolicyValidator _passwordValidator;
    private readonly PasswordHasher<AppUser> _hasher = new();

    public LocalAuthService(
        IDbContextFactory<AppDbContext> dbFactory,
        IOptions<SecurityOptions> securityOptions,
        IAuditWriter auditWriter,
        IDateTimeProvider clock,
        PasswordPolicyValidator passwordValidator)
    {
        _dbFactory = dbFactory;
        _securityOptions = securityOptions;
        _auditWriter = auditWriter;
        _clock = clock;
        _passwordValidator = passwordValidator;
    }

    public async Task<bool> NeedsInitializationAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return !await db.AppUsers.AnyAsync(u => u.Role == UserRole.Admin && u.IsActive, cancellationToken);
    }

    public async Task<(bool Success, ClaimsPrincipal? Principal, IReadOnlyList<string> Errors)> InitializeFirstAdminAsync(
        string username,
        string displayName,
        string email,
        string password,
        CancellationToken cancellationToken = default)
    {
        var normalizedUsername = (username ?? string.Empty).Trim();
        var cleanDisplayName = (displayName ?? string.Empty).Trim();
        var cleanEmail = (email ?? string.Empty).Trim();

        var errors = new List<string>();
        if (normalizedUsername.Length < 3 || normalizedUsername.Length > 64)
        {
            errors.Add("Username must be between 3 and 64 characters long.");
        }
        if (string.IsNullOrWhiteSpace(cleanDisplayName))
        {
            errors.Add("Display name is required.");
        }

        var (policyValid, policyErrors) = _passwordValidator.Validate(password);
        if (!policyValid)
        {
            errors.AddRange(policyErrors);
        }

        if (errors.Count > 0)
        {
            return (false, null, errors);
        }

        await InitAdminLock.WaitAsync(cancellationToken);
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
            if (await db.AppUsers.AnyAsync(u => u.Role == UserRole.Admin && u.IsActive, cancellationToken))
            {
                return (false, null, ["System is already initialized."]);
            }

            if (await db.AppUsers.AnyAsync(u => u.Username == normalizedUsername, cancellationToken))
            {
                return (false, null, ["Username is already taken."]);
            }

            var defaultTeamId = await db.Teams
                .Where(t => t.IsActive)
                .Select(t => (Guid?)t.Id)
                .FirstOrDefaultAsync(cancellationToken);

            var admin = new AppUser
            {
                Username = normalizedUsername,
                DisplayName = cleanDisplayName,
                Email = cleanEmail,
                Role = UserRole.Admin,
                TeamId = defaultTeamId,
                IsLocalAccount = true,
                MustChangePassword = false,
                SecurityStamp = Guid.NewGuid().ToString("N"),
                IsActive = true,
                CreatedAtUtc = _clock.UtcNow
            };
            admin.PasswordHash = _hasher.HashPassword(admin, password);
            db.AppUsers.Add(admin);
            await db.SaveChangesAsync(cancellationToken);

            admin = await db.AppUsers.Include(u => u.Team).FirstAsync(u => u.Id == admin.Id, cancellationToken);
            var actor = ToCurrentUserInfo(admin);
            _auditWriter.Record(db, AuditEventType.UserCreated, nameof(AppUser), admin.Id, actor,
                "Initial local administrator created via setup");
            _auditWriter.Record(db, AuditEventType.LoginSucceeded, nameof(AppUser), admin.Id, actor,
                "Initial administrator signed in");
            await db.SaveChangesAsync(cancellationToken);

            return (true, BuildPrincipal(admin, CookieAuthenticationDefaults.AuthenticationScheme), []);
        }
        finally
        {
            InitAdminLock.Release();
        }
    }

    public async Task<ClaimsPrincipal?> AuthenticateAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
        => (await AuthenticateWithDetailsAsync(username, password, cancellationToken)).Principal;

    public async Task<LocalAuthResult> AuthenticateWithDetailsAsync(
        string username,
        string password,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
        {
            return new LocalAuthResult(null, false, false, "Username and password are required.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var normalized = username.Trim();
        var now = _clock.UtcNow;
        var sec = _securityOptions.Value;

        var user = await db.AppUsers
            .Include(u => u.Team)
            .FirstOrDefaultAsync(u => u.Username == normalized && u.IsLocalAccount, cancellationToken);

        if (user is null || !user.IsActive || string.IsNullOrWhiteSpace(user.PasswordHash))
        {
            var unknownActor = new CurrentUserInfo(Guid.Empty, normalized, normalized, string.Empty, UserRole.Viewer, null, string.Empty);
            _auditWriter.Record(db, AuditEventType.LoginFailed, nameof(AppUser), Guid.Empty, unknownActor,
                $"Failed local login attempt for unknown or inactive user '{normalized}'");
            await db.SaveChangesAsync(cancellationToken);
            return new LocalAuthResult(null, false, false, "Invalid username or password.");
        }

        var actor = ToCurrentUserInfo(user);

        if (user.LockoutEndUtc.HasValue && user.LockoutEndUtc.Value > now)
        {
            _auditWriter.Record(db, AuditEventType.LoginFailed, nameof(AppUser), user.Id, actor,
                $"Login attempt blocked while account is locked until {user.LockoutEndUtc:yyyy-MM-dd HH:mm} UTC");
            await db.SaveChangesAsync(cancellationToken);
            return new LocalAuthResult(null, true, false, "Account is temporarily locked due to multiple failed sign-in attempts.");
        }

        var verifyResult = _hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verifyResult == PasswordVerificationResult.Failed)
        {
            user.FailedLoginAttempts++;
            var maxAttempts = Math.Max(1, sec.MaxFailedLoginAttempts);
            if (user.FailedLoginAttempts >= maxAttempts)
            {
                user.LockoutEndUtc = now.AddMinutes(Math.Max(1, sec.LockoutMinutes));
                user.FailedLoginAttempts = 0;
                _auditWriter.Record(db, AuditEventType.AccountLockedOut, nameof(AppUser), user.Id, actor,
                    $"Account locked for {sec.LockoutMinutes} minutes after {maxAttempts} failed login attempts");
                await db.SaveChangesAsync(cancellationToken);
                return new LocalAuthResult(null, true, false, "Account is temporarily locked due to multiple failed sign-in attempts.");
            }

            _auditWriter.Record(db, AuditEventType.LoginFailed, nameof(AppUser), user.Id, actor,
                $"Failed local login attempt ({user.FailedLoginAttempts}/{maxAttempts})");
            await db.SaveChangesAsync(cancellationToken);
            return new LocalAuthResult(null, false, false, "Invalid username or password.");
        }

        user.FailedLoginAttempts = 0;
        user.LockoutEndUtc = null;
        if (string.IsNullOrWhiteSpace(user.SecurityStamp))
        {
            user.SecurityStamp = Guid.NewGuid().ToString("N");
        }

        _auditWriter.Record(db, AuditEventType.LoginSucceeded, nameof(AppUser), user.Id, actor,
            "Local login succeeded");
        await db.SaveChangesAsync(cancellationToken);

        var principal = BuildPrincipal(user, CookieAuthenticationDefaults.AuthenticationScheme);
        return new LocalAuthResult(principal, false, user.MustChangePassword, null);
    }

    public async Task<ChangePasswordResult> ChangePasswordAsync(
        Guid userId,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        var (policyValid, policyErrors) = _passwordValidator.Validate(newPassword);
        if (!policyValid)
        {
            return new ChangePasswordResult(false, null, policyErrors);
        }

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        var user = await db.AppUsers
            .Include(u => u.Team)
            .FirstOrDefaultAsync(u => u.Id == userId && u.IsLocalAccount && u.IsActive, cancellationToken);

        if (user is null)
        {
            return new ChangePasswordResult(false, null, ["Local account not found."]);
        }

        var currentCheck = _hasher.VerifyHashedPassword(user, user.PasswordHash, currentPassword);
        if (currentCheck == PasswordVerificationResult.Failed)
        {
            return new ChangePasswordResult(false, null, ["Current password is incorrect."]);
        }

        if (_hasher.VerifyHashedPassword(user, user.PasswordHash, newPassword) != PasswordVerificationResult.Failed)
        {
            return new ChangePasswordResult(false, null, ["New password must differ from the current password."]);
        }

        user.PasswordHash = _hasher.HashPassword(user, newPassword);
        user.MustChangePassword = false;
        user.FailedLoginAttempts = 0;
        user.LockoutEndUtc = null;
        user.SecurityStamp = Guid.NewGuid().ToString("N");

        _auditWriter.Record(db, AuditEventType.PasswordChanged, nameof(AppUser), user.Id, ToCurrentUserInfo(user),
            "Password changed and security stamp rotated");
        await db.SaveChangesAsync(cancellationToken);

        return new ChangePasswordResult(true, BuildPrincipal(user, CookieAuthenticationDefaults.AuthenticationScheme), []);
    }

    public async Task RecordLogoutAsync(CurrentUserInfo actor, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        _auditWriter.Record(db, AuditEventType.Logout, nameof(AppUser), actor.UserId, actor, "User signed out");
        await db.SaveChangesAsync(cancellationToken);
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
            new(SlimCabClaimTypes.TeamName, user.Team?.Name ?? string.Empty),
            new(SlimCabClaimTypes.SecurityStamp, user.SecurityStamp),
            new(SlimCabClaimTypes.MustChangePassword, user.MustChangePassword ? "true" : "false"),
            new(SlimCabClaimTypes.IssuedAtUtc, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString())
        };

        return new ClaimsPrincipal(new ClaimsIdentity(claims, authenticationType));
    }

    private static CurrentUserInfo ToCurrentUserInfo(AppUser user)
        => new(
            user.Id,
            user.Username,
            user.DisplayName,
            user.Email,
            user.Role,
            user.TeamId,
            user.Team?.Name ?? string.Empty,
            user.IsLocalAccount);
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
            user.Team?.Name ?? string.Empty,
            user.IsLocalAccount);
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
        var securityOptions = configuration.GetSection(SecurityOptions.SectionName).Get<SecurityOptions>() ?? new SecurityOptions();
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
            options.ExpireTimeSpan = TimeSpan.FromMinutes(Math.Max(5, securityOptions.SessionTimeoutMinutes));
            options.SlidingExpiration = true;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = securityOptions.RequireSecureCookies
                ? CookieSecurePolicy.Always
                : CookieSecurePolicy.SameAsRequest;
            options.Events = new CookieAuthenticationEvents
            {
                OnValidatePrincipal = async context =>
                {
                    var userIdRaw = context.Principal?.FindFirstValue(SlimCabClaimTypes.UserId);
                    var claimStamp = context.Principal?.FindFirstValue(SlimCabClaimTypes.SecurityStamp);
                    if (!Guid.TryParse(userIdRaw, out var userId) || string.IsNullOrWhiteSpace(claimStamp))
                    {
                        context.RejectPrincipal();
                        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                        return;
                    }

                    var dbFactory = context.HttpContext.RequestServices.GetRequiredService<IDbContextFactory<AppDbContext>>();
                    await using var db = await dbFactory.CreateDbContextAsync(context.HttpContext.RequestAborted);
                    var userState = await db.AppUsers.AsNoTracking()
                        .Where(u => u.Id == userId)
                        .Select(u => new { u.IsActive, u.SecurityStamp })
                        .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

                    if (userState is null || !userState.IsActive || !string.Equals(userState.SecurityStamp, claimStamp, StringComparison.Ordinal))
                    {
                        context.RejectPrincipal();
                        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                        return;
                    }

                    var secOpts = context.HttpContext.RequestServices.GetRequiredService<IOptions<SecurityOptions>>().Value;
                    if (secOpts.AbsoluteSessionTimeoutMinutes > 0)
                    {
                        var issuedRaw = context.Principal?.FindFirstValue(SlimCabClaimTypes.IssuedAtUtc);
                        if (!long.TryParse(issuedRaw, out var issuedUnix)
                            || DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(issuedUnix)
                                > TimeSpan.FromMinutes(secOpts.AbsoluteSessionTimeoutMinutes))
                        {
                            context.RejectPrincipal();
                            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                        }
                    }
                }
            };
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
                        var auditWriter = context.HttpContext.RequestServices
                            .GetRequiredService<IAuditWriter>();

                        var subject = context.Principal.FindFirstValue("sub")
                            ?? context.Principal.FindFirstValue(ClaimTypes.NameIdentifier);
                        if (string.IsNullOrWhiteSpace(subject))
                        {
                            context.Fail("Missing sub claim.");
                            return;
                        }

                        var issuer = context.Principal.FindFirstValue("iss")
                            ?? settings.Authority;
                        var scopedSubject = $"{issuer}|{subject}";

                        var displayName = context.Principal.FindFirstValue(settings.NameClaimType)
                            ?? context.Principal.FindFirstValue("preferred_username")
                            ?? "User";
                        var email = context.Principal.FindFirstValue(settings.EmailClaimType) ?? string.Empty;
                        var username = context.Principal.FindFirstValue("preferred_username")
                            ?? (!string.IsNullOrWhiteSpace(email) ? email : subject);

                        var role = ResolveHighestRole(context.Principal, settings);
                        var teamClaim = context.Principal.FindFirstValue(settings.TeamClaimType);

                        await LocalAuthService.InitAdminLock.WaitAsync(context.HttpContext.RequestAborted);
                        try
                        {
                            await using var db = await dbFactory.CreateDbContextAsync(context.HttpContext.RequestAborted);
                            var user = await db.AppUsers
                                .Include(u => u.Team)
                                .FirstOrDefaultAsync(
                                    u => !u.IsLocalAccount && (u.ExternalSubject == scopedSubject || u.ExternalSubject == subject),
                                    context.HttpContext.RequestAborted);

                            if (user is { IsActive: false })
                            {
                                var blockedActor = new CurrentUserInfo(
                                    user.Id, user.Username, user.DisplayName, user.Email,
                                    user.Role, user.TeamId, user.Team?.Name ?? string.Empty, false);
                                auditWriter.Record(db, AuditEventType.LoginFailed, nameof(AppUser), user.Id, blockedActor,
                                    "Deactivated OIDC user sign-in blocked");
                                await db.SaveChangesAsync(context.HttpContext.RequestAborted);
                                context.Fail("Account inactive.");
                                context.Response.Redirect("/auth/access-denied");
                                context.HandleResponse();
                                return;
                            }

                            var hasRoleMapping = settings.GroupToRoleMapping.Count > 0;
                            var needsInitialAdmin = !hasRoleMapping && !await db.AppUsers.AnyAsync(
                                u => u.Role == UserRole.Admin && u.IsActive,
                                context.HttpContext.RequestAborted);
                            if (needsInitialAdmin)
                            {
                                role = UserRole.Admin;
                            }

                            Guid? resolvedTeamId = user?.TeamId;
                            if (!string.IsNullOrWhiteSpace(teamClaim))
                            {
                                var matchedTeam = await db.Teams
                                    .FirstOrDefaultAsync(t => t.IsActive && (t.Name == teamClaim || t.ShortCode == teamClaim),
                                        context.HttpContext.RequestAborted);
                                if (matchedTeam is not null)
                                {
                                    resolvedTeamId = matchedTeam.Id;
                                }
                            }

                            resolvedTeamId ??= await db.Teams
                                .Where(t => t.IsActive)
                                .Select(t => (Guid?)t.Id)
                                .FirstOrDefaultAsync(context.HttpContext.RequestAborted);

                            UserRole? oidcPreviousRole = null;
                            if (user is null)
                            {
                                var effectiveUsername = username;
                                if (await db.AppUsers.AnyAsync(u => u.Username == effectiveUsername, context.HttpContext.RequestAborted))
                                {
                                    var hashSuffix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scopedSubject)))[..8].ToLowerInvariant();
                                    effectiveUsername = $"{username}-{hashSuffix}";
                                }

                                user = new AppUser
                                {
                                    ExternalSubject = scopedSubject,
                                    Username = effectiveUsername,
                                    DisplayName = displayName,
                                    Email = email,
                                    Role = role,
                                    TeamId = resolvedTeamId,
                                    IsLocalAccount = false,
                                    SecurityStamp = Guid.NewGuid().ToString("N"),
                                    IsActive = true,
                                    CreatedAtUtc = DateTime.UtcNow
                                };
                                db.AppUsers.Add(user);
                            }
                            else
                            {
                                if (string.Equals(user.ExternalSubject, subject, StringComparison.Ordinal))
                                {
                                    user.ExternalSubject = scopedSubject;
                                }
                                user.DisplayName = displayName;
                                user.Email = email;
                                if (needsInitialAdmin)
                                {
                                    if (user.Role != UserRole.Admin)
                                    {
                                        oidcPreviousRole = user.Role;
                                        user.SecurityStamp = Guid.NewGuid().ToString("N");
                                    }
                                    user.Role = UserRole.Admin;
                                }
                                else if (hasRoleMapping)
                                {
                                    if (user.Role != role)
                                    {
                                        oidcPreviousRole = user.Role;
                                        user.SecurityStamp = Guid.NewGuid().ToString("N");
                                    }
                                    user.Role = role;
                                }
                                if (resolvedTeamId.HasValue && user.TeamId is null)
                                {
                                    user.TeamId = resolvedTeamId;
                                }
                                if (string.IsNullOrWhiteSpace(user.SecurityStamp))
                                {
                                    user.SecurityStamp = Guid.NewGuid().ToString("N");
                                }
                            }

                            await db.SaveChangesAsync(context.HttpContext.RequestAborted);
                            user = await db.AppUsers.Include(u => u.Team).FirstAsync(u => u.Id == user.Id, context.HttpContext.RequestAborted);

                            var actor = new CurrentUserInfo(
                                user.Id, user.Username, user.DisplayName, user.Email,
                                user.Role, user.TeamId, user.Team?.Name ?? string.Empty, false);
                            if (oidcPreviousRole.HasValue)
                            {
                                auditWriter.Record(
                                    db,
                                    AuditEventType.RoleChanged,
                                    nameof(AppUser),
                                    user.Id,
                                    actor,
                                    $"OIDC role synchronized from {oidcPreviousRole.Value} to {user.Role} (security stamp rotated)");
                            }
                            var summary = needsInitialAdmin
                                ? "OIDC login succeeded (initial administrator provisioned)"
                                : "OIDC login succeeded";
                            auditWriter.Record(db, AuditEventType.LoginSucceeded, nameof(AppUser), user.Id, actor, summary);
                            await db.SaveChangesAsync(context.HttpContext.RequestAborted);

                            context.Principal = LocalAuthService.BuildPrincipal(user, OpenIdConnectDefaults.AuthenticationScheme);
                        }
                        finally
                        {
                            LocalAuthService.InitAdminLock.Release();
                        }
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

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Common;
using SlimCAB.Infrastructure.Auth;
using SlimCAB.Infrastructure.Persistence;

namespace SlimCAB.Web.Endpoints;

/// <summary>
/// Maps hardened cookie/OIDC authentication, password change endpoints, and the health check.
/// </summary>
public static class AuthAndHealthEndpoints
{
    public static IEndpointRouteBuilder MapAuthAndHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", async (IDbContextFactory<AppDbContext> dbFactory, CancellationToken ct) =>
        {
            await using var db = await dbFactory.CreateDbContextAsync(ct);
            var canConnect = await db.Database.CanConnectAsync(ct);
            return canConnect
                ? Results.Ok(new { status = "healthy", utc = DateTime.UtcNow })
                : Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }).AllowAnonymous();

        app.MapPost("/auth/local-setup", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            LocalAuthService localAuth,
            IOptions<AuthOptions> authOptions,
            IOptions<SecurityOptions> securityOptions,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            if (!await ValidateAntiforgeryAsync(httpContext, antiforgery))
            {
                return Results.BadRequest("Invalid antiforgery token.");
            }

            if (string.Equals(authOptions.Value.Mode, "Oidc", StringComparison.OrdinalIgnoreCase))
            {
                return Results.Redirect("/auth/login");
            }

            var form = await httpContext.Request.ReadFormAsync(ct);

            var expectedSetupToken = securityOptions.Value.BootstrapSetupToken;
            if (!string.IsNullOrWhiteSpace(expectedSetupToken))
            {
                var providedToken = form["setupToken"].ToString();
                if (!FixedTimeEqualsUtf8(expectedSetupToken.Trim(), providedToken.Trim()))
                {
                    var logger = loggerFactory.CreateLogger("SlimCAB.Auth.Setup");
                    var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty;
                    var traceId = Activity.Current?.Id ?? httpContext.TraceIdentifier;
                    logger.LogWarning(
                        "AUDIT SetupTokenFailed ClientIp={ClientIp} TraceId={TraceId} Summary=Invalid bootstrap setup token supplied",
                        clientIp,
                        traceId);
                    return Results.Redirect("/auth/setup?error=" + Uri.EscapeDataString("Invalid setup token."));
                }
            }

            var username = form["username"].ToString();
            var displayName = form["displayName"].ToString();
            var email = form["email"].ToString();
            var password = form["password"].ToString();
            var confirmPassword = form["confirmPassword"].ToString();

            if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
            {
                return Results.Redirect("/auth/setup?error=" + Uri.EscapeDataString("Passwords do not match."));
            }

            var result = await localAuth.InitializeFirstAdminAsync(username, displayName, email, password, ct);
            if (!result.Success || result.Principal is null)
            {
                var message = string.Join(" ", result.Errors);
                return Results.Redirect("/auth/setup?error=" + Uri.EscapeDataString(message));
            }

            await httpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                result.Principal,
                new AuthenticationProperties { IsPersistent = securityOptions.Value.PersistentSessions });

            return Results.LocalRedirect("/");
        }).AllowAnonymous().RequireRateLimiting("login");

        app.MapPost("/auth/local-login", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            LocalAuthService localAuth,
            IOptions<AuthOptions> authOptions,
            IOptions<SecurityOptions> securityOptions,
            CancellationToken ct) =>
        {
            if (!await ValidateAntiforgeryAsync(httpContext, antiforgery))
            {
                return Results.BadRequest("Invalid antiforgery token.");
            }

            if (string.Equals(authOptions.Value.Mode, "Oidc", StringComparison.OrdinalIgnoreCase))
            {
                return Results.Redirect("/auth/oidc-login");
            }

            var form = await httpContext.Request.ReadFormAsync(ct);
            var username = form["username"].ToString();
            var password = form["password"].ToString();
            var rawReturnUrl = form["returnUrl"].ToString();
            var returnUrl = IsSafeLocalUrl(rawReturnUrl) ? rawReturnUrl : "/";

            var authResult = await localAuth.AuthenticateWithDetailsAsync(username, password, ct);
            if (authResult.Principal is null)
            {
                return Results.Redirect($"/auth/login?error=invalid&returnUrl={Uri.EscapeDataString(returnUrl)}");
            }

            await httpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                authResult.Principal,
                new AuthenticationProperties { IsPersistent = securityOptions.Value.PersistentSessions });

            return authResult.MustChangePassword
                ? Results.LocalRedirect("/auth/change-password")
                : Results.LocalRedirect(returnUrl);
        }).AllowAnonymous().RequireRateLimiting("login");

        app.MapPost("/auth/local-change-password", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            LocalAuthService localAuth,
            ICurrentUserAccessor currentUserAccessor,
            IOptions<SecurityOptions> securityOptions,
            CancellationToken ct) =>
        {
            if (!await ValidateAntiforgeryAsync(httpContext, antiforgery))
            {
                return Results.BadRequest("Invalid antiforgery token.");
            }

            var actor = await currentUserAccessor.GetCurrentUserAsync(ct);
            if (actor is null || !actor.IsLocalAccount)
            {
                return Results.Redirect("/auth/login");
            }

            var form = await httpContext.Request.ReadFormAsync(ct);
            var currentPassword = form["currentPassword"].ToString();
            var newPassword = form["newPassword"].ToString();
            var confirmPassword = form["confirmPassword"].ToString();

            if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
            {
                return Results.Redirect("/auth/change-password?error=" + Uri.EscapeDataString("New passwords do not match."));
            }

            var result = await localAuth.ChangePasswordAsync(actor.UserId, currentPassword, newPassword, ct);
            if (!result.Success || result.RefreshedPrincipal is null)
            {
                var message = string.Join(" ", result.Errors);
                return Results.Redirect("/auth/change-password?error=" + Uri.EscapeDataString(message));
            }

            await httpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                result.RefreshedPrincipal,
                new AuthenticationProperties { IsPersistent = securityOptions.Value.PersistentSessions });

            return Results.LocalRedirect("/");
        }).RequireAuthorization().RequireRateLimiting("login");

        app.MapGet("/auth/oidc-login", (string? returnUrl, IOptions<AuthOptions> authOptions) =>
        {
            var safeReturnUrl = IsSafeLocalUrl(returnUrl) ? returnUrl! : "/";

            if (string.IsNullOrWhiteSpace(authOptions.Value.Oidc.Authority))
            {
                return Results.Redirect("/auth/login");
            }

            return Results.Challenge(
                new AuthenticationProperties { RedirectUri = safeReturnUrl },
                [OpenIdConnectDefaults.AuthenticationScheme]);
        }).AllowAnonymous();

        app.MapPost("/auth/logout", async (
            HttpContext httpContext,
            IAntiforgery antiforgery,
            LocalAuthService localAuth,
            ICurrentUserAccessor currentUserAccessor,
            IOptions<AuthOptions> authOptions,
            CancellationToken ct) =>
        {
            if (!await ValidateAntiforgeryAsync(httpContext, antiforgery))
            {
                return Results.BadRequest("Invalid antiforgery token.");
            }

            var actor = await currentUserAccessor.GetCurrentUserAsync(ct);
            if (actor is not null)
            {
                await localAuth.RecordLogoutAsync(actor, ct);
            }

            var opts = authOptions.Value;
            var useOidc = (string.Equals(opts.Mode, "Oidc", StringComparison.OrdinalIgnoreCase)
                || string.Equals(opts.Mode, "Hybrid", StringComparison.OrdinalIgnoreCase))
                && !string.IsNullOrWhiteSpace(opts.Oidc.Authority)
                && !string.IsNullOrWhiteSpace(opts.Oidc.ClientId);

            if (actor is { IsLocalAccount: false } && useOidc)
            {
                return Results.SignOut(
                    new AuthenticationProperties { RedirectUri = "/auth/login" },
                    [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]);
            }

            await httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.LocalRedirect("/auth/login");
        }).AllowAnonymous();

        return app;
    }

    private static async Task<bool> ValidateAntiforgeryAsync(HttpContext httpContext, IAntiforgery antiforgery)
    {
        try
        {
            await antiforgery.ValidateRequestAsync(httpContext);
            return true;
        }
        catch (AntiforgeryValidationException)
        {
            return false;
        }
    }

    private static bool FixedTimeEqualsUtf8(string expected, string candidate)
    {
        if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(candidate))
        {
            return false;
        }

        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var candidateBytes = Encoding.UTF8.GetBytes(candidate);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, candidateBytes);
    }

    private static bool IsSafeLocalUrl(string? url)
        => !string.IsNullOrWhiteSpace(url)
            && url.StartsWith('/')
            && !url.StartsWith("//", StringComparison.Ordinal)
            && !url.StartsWith("/\\", StringComparison.Ordinal);
}

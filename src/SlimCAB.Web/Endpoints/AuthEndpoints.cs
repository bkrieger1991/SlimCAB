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

        app.MapPost("/auth/local-login", async (
            HttpContext httpContext,
            LocalAuthService localAuth,
            IOptions<AuthOptions> authOptions,
            CancellationToken ct) =>
        {
            if (string.Equals(authOptions.Value.Mode, "Oidc", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(authOptions.Value.Oidc.Authority))
            {
                return Results.Redirect("/auth/oidc-login");
            }

            var form = await httpContext.Request.ReadFormAsync(ct);
            var username = form["username"].ToString();
            var password = form["password"].ToString();
            var returnUrl = form["returnUrl"].ToString();
            if (string.IsNullOrWhiteSpace(returnUrl) || !Uri.IsWellFormedUriString(returnUrl, UriKind.Relative))
            {
                returnUrl = "/";
            }

            var authResult = await localAuth.AuthenticateWithDetailsAsync(username, password, ct);
            if (authResult.Principal is null)
            {
                var errorCode = authResult.IsLockedOut ? "locked" : "invalid";
                return Results.Redirect($"/auth/login?error={errorCode}&returnUrl={Uri.EscapeDataString(returnUrl)}");
            }

            await httpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                authResult.Principal,
                new AuthenticationProperties { IsPersistent = true });

            return authResult.MustChangePassword
                ? Results.Redirect("/auth/change-password")
                : Results.Redirect(returnUrl);
        }).AllowAnonymous().DisableAntiforgery().RequireRateLimiting("login");

        app.MapPost("/auth/local-change-password", async (
            HttpContext httpContext,
            LocalAuthService localAuth,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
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
                new AuthenticationProperties { IsPersistent = true });

            return Results.Redirect("/");
        }).RequireAuthorization().DisableAntiforgery();

        app.MapGet("/auth/oidc-login", (string? returnUrl, IOptions<AuthOptions> authOptions) =>
        {
            var safeReturnUrl = !string.IsNullOrWhiteSpace(returnUrl) && Uri.IsWellFormedUriString(returnUrl, UriKind.Relative)
                ? returnUrl
                : "/";

            if (string.IsNullOrWhiteSpace(authOptions.Value.Oidc.Authority))
            {
                return Results.Redirect("/auth/login");
            }

            return Results.Challenge(
                new AuthenticationProperties { RedirectUri = safeReturnUrl },
                [OpenIdConnectDefaults.AuthenticationScheme]);
        }).AllowAnonymous();

        app.MapGet("/auth/logout", async (
            HttpContext httpContext,
            LocalAuthService localAuth,
            ICurrentUserAccessor currentUserAccessor,
            CancellationToken ct) =>
        {
            var actor = await currentUserAccessor.GetCurrentUserAsync(ct);
            if (actor is not null)
            {
                await localAuth.RecordLogoutAsync(actor, ct);
            }

            await httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Redirect("/auth/login");
        }).AllowAnonymous();

        return app;
    }
}

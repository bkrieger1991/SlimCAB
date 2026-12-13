using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SlimCAB.Infrastructure.Auth;
using SlimCAB.Infrastructure.Persistence;

namespace SlimCAB.Web.Endpoints;

/// <summary>
/// Maps cookie/OIDC authentication endpoints and the container health check.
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

            var principal = await localAuth.AuthenticateAsync(username, password, ct);
            if (principal is null)
            {
                return Results.Redirect($"/auth/login?error=invalid&returnUrl={Uri.EscapeDataString(returnUrl)}");
            }

            await httpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                principal,
                new AuthenticationProperties { IsPersistent = true });

            return Results.Redirect(returnUrl);
        }).AllowAnonymous().DisableAntiforgery();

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

        app.MapGet("/auth/logout", async (HttpContext httpContext) =>
        {
            await httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Redirect("/auth/login");
        }).AllowAnonymous();

        return app;
    }
}

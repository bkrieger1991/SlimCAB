using Microsoft.Extensions.Options;
using SlimCAB.Application.Common;

namespace SlimCAB.Web.Endpoints;

/// <summary>
/// Serves an optional mounted custom stylesheet so self-hosted deployments can override theme colors.
/// </summary>
public static class BrandingEndpoints
{
    private const long MaxCustomCssBytes = 512 * 1024;

    public static IEndpointRouteBuilder MapBrandingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/branding/custom.css", async (
            HttpContext httpContext,
            IOptions<BrandingOptions> brandingOptions,
            CancellationToken ct) =>
        {
            httpContext.Response.Headers.CacheControl = "no-cache";

            var rawPath = brandingOptions.Value.CustomCssPath;
            if (string.IsNullOrWhiteSpace(rawPath))
            {
                return Results.Content("/* Custom CSS disabled */\n", "text/css; charset=utf-8");
            }

            var fullPath = Path.GetFullPath(rawPath);
            if (!File.Exists(fullPath))
            {
                return Results.Content("/* No custom theme mounted */\n", "text/css; charset=utf-8");
            }

            var info = new FileInfo(fullPath);
            if (info.Length > MaxCustomCssBytes)
            {
                return Results.Content("/* Custom CSS exceeds 512 KB limit */\n", "text/css; charset=utf-8");
            }

            var css = await File.ReadAllTextAsync(fullPath, ct);
            return Results.Content(css, "text/css; charset=utf-8");
        }).AllowAnonymous();

        return app;
    }
}

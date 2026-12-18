using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using MudBlazor.Services;
using SlimCAB.Application;
using SlimCAB.Application.Common;
using SlimCAB.Infrastructure;
using SlimCAB.Infrastructure.Auth;
using SlimCAB.Infrastructure.Configuration;
using SlimCAB.Infrastructure.Persistence;
using SlimCAB.Web.Components;
using SlimCAB.Web.Endpoints;
using SlimCAB.Web.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddDockerSecrets();

var securityOptions = builder.Configuration.GetSection(SecurityOptions.SectionName).Get<SecurityOptions>()
    ?? new SecurityOptions();
var keysPath = Path.GetFullPath(securityOptions.DataProtectionKeysPath);
Directory.CreateDirectory(keysPath);

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(keysPath))
    .SetApplicationName("SlimCAB");

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("login", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    options.AddPolicy("ingest", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();
builder.Services.AddMudServices();
builder.Services.AddScoped<AppStateNotifier>();
builder.Services.AddScoped<GuidePreferenceService>();
builder.Services.AddScoped<AuthenticationStateProvider, RevalidatingSlimCabAuthStateProvider>();
builder.Services.AddSlimCabApplication();
builder.Services.AddSlimCabInfrastructure(builder.Configuration);
builder.Services.Configure<FeedOptions>(builder.Configuration.GetSection(FeedOptions.SectionName));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
    await initializer.InitializeAsync();

    var shouldSeedSample = args.Contains("--seed-sample-data", StringComparer.OrdinalIgnoreCase)
        || builder.Configuration.GetValue<bool>("Seed:SampleData");

    if (shouldSeedSample)
    {
        var seeder = scope.ServiceProvider.GetRequiredService<ISampleDataSeeder>();
        await seeder.SeedAsync();
    }
}

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    context.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
    context.Response.Headers["Content-Security-Policy"] =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self' data:; connect-src 'self' ws: wss:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    await next();
});

app.UseStaticFiles();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true
        && string.Equals(context.User.FindFirstValue(SlimCabClaimTypes.MustChangePassword), "true", StringComparison.OrdinalIgnoreCase))
    {
        var path = context.Request.Path;
        var allowed = path.StartsWithSegments("/auth/change-password")
            || path.StartsWithSegments("/auth/local-change-password")
            || path.StartsWithSegments("/auth/logout")
            || path.StartsWithSegments("/Error")
            || path.StartsWithSegments("/branding")
            || path.StartsWithSegments("/health")
            || path.StartsWithSegments("/css")
            || path.StartsWithSegments("/_content")
            || path.StartsWithSegments("/_framework");

        if (!allowed)
        {
            context.Response.Redirect("/auth/change-password");
            return;
        }
    }

    await next();
});

app.UseAntiforgery();

app.MapAuthAndHealthEndpoints();
app.MapBrandingEndpoints();
app.MapReportEndpoints();
app.MapFeedEndpoints();
app.MapInboundIntegrationEndpoints();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

public partial class Program;

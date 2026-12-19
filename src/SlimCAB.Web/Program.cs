using System.Net;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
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

var useJsonConsole = builder.Configuration.GetValue<bool?>("Logging:UseJsonConsole")
    ?? !builder.Environment.IsDevelopment();
if (useJsonConsole)
{
    builder.Logging.AddJsonConsole(options =>
    {
        options.IncludeScopes = false;
        options.UseUtcTimestamp = true;
        options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    });
}

var securityOptions = builder.Configuration.GetSection(SecurityOptions.SectionName).Get<SecurityOptions>()
    ?? new SecurityOptions();
var keysPath = Path.GetFullPath(securityOptions.DataProtectionKeysPath);
Directory.CreateDirectory(keysPath);
if (!OperatingSystem.IsWindows())
{
    try
    {
        File.SetUnixFileMode(keysPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
    catch
    {
        // Best-effort hardening when filesystem does not support POSIX permissions.
    }
}

var dataProtectionBuilder = builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(keysPath))
    .SetApplicationName("SlimCAB");

if (!string.IsNullOrWhiteSpace(securityOptions.DataProtectionCertificatePath))
{
    var certPath = Path.GetFullPath(securityOptions.DataProtectionCertificatePath);
    var cert = X509CertificateLoader.LoadPkcs12FromFile(certPath, securityOptions.DataProtectionCertificatePassword);
    dataProtectionBuilder.ProtectKeysWithCertificate(cert);
}

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = Math.Max(1, securityOptions.ForwardLimit);

    if (securityOptions.TrustAllProxies)
    {
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
    }
    else
    {
        foreach (var rawProxy in securityOptions.TrustedProxies ?? [])
        {
            if (IPAddress.TryParse(rawProxy?.Trim(), out var proxyIp))
            {
                options.KnownProxies.Add(proxyIp);
            }
        }

        foreach (var rawNetwork in securityOptions.TrustedNetworks ?? [])
        {
            if (System.Net.IPNetwork.TryParse(rawNetwork?.Trim(), out var network))
            {
                options.KnownIPNetworks.Add(network);
            }
        }
    }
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
    options.AddPolicy("feeds", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 60,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    options.AddPolicy("reports", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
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

var effectiveAuthOptions = app.Services.GetRequiredService<IOptions<AuthOptions>>().Value;
var oidcOrigin = string.Empty;
var isOidcMode = string.Equals(effectiveAuthOptions.Mode, "Oidc", StringComparison.OrdinalIgnoreCase)
    || string.Equals(effectiveAuthOptions.Mode, "Hybrid", StringComparison.OrdinalIgnoreCase);
if (isOidcMode
    && Uri.TryCreate(effectiveAuthOptions.Oidc.Authority?.Trim(), UriKind.Absolute, out var oidcUri)
    && (string.Equals(oidcUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        || string.Equals(oidcUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)))
{
    oidcOrigin = $" {oidcUri.Scheme}://{oidcUri.Authority}";
}

var contentSecurityPolicy =
    $"default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; font-src 'self' data:; connect-src 'self' ws: wss:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'{oidcOrigin}";

app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    context.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
    context.Response.Headers["Content-Security-Policy"] = contentSecurityPolicy;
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

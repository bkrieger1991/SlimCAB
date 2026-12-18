using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Infrastructure.Auth;
using SlimCAB.Infrastructure.Persistence;

namespace SlimCAB.Tests.Security;

/// <summary>
/// Hosts the full SlimCAB web pipeline in-memory with an isolated SQLite database and Data Protection key ring.
/// </summary>
public sealed partial class SlimCabApiFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string SentinelTitle = "CONFIDENTIAL-ERP-CUTOVER-9941";
    public const string SentinelSummary = "INTERNAL-SECRET-SUMMARY-7721";
    public const string SentinelRollback = "INTERNAL-ROLLBACK-PLAN-5510";

    public const string AdminUsername = "fixture.admin";
    public const string AdminPassword = "FixtureAdmin!2026";

    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "slimcab-api-test-" + Guid.NewGuid().ToString("N"));
    private readonly bool _initializeWithAdminAndData;
    private readonly IDictionary<string, string?>? _extraConfig;

    public Guid SentinelChangeId { get; private set; }
    public string ValidInboundApiKey { get; private set; } = string.Empty;

    public SlimCabApiFixture()
        : this(initializeWithAdminAndData: true, extraConfig: null)
    {
    }

    internal SlimCabApiFixture(bool initializeWithAdminAndData, IDictionary<string, string?>? extraConfig = null)
    {
        _initializeWithAdminAndData = initializeWithAdminAndData;
        _extraConfig = extraConfig;
    }

    public static string[] Sentinels => [SentinelTitle, SentinelSummary, SentinelRollback];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(_tempDir);
        Directory.CreateDirectory(Path.Combine(_tempDir, "keys"));

        builder.UseEnvironment("Production");
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var overrides = new Dictionary<string, string?>
            {
                ["Database:Provider"] = "Sqlite",
                ["Database:ConnectionString"] = $"Data Source={Path.Combine(_tempDir, "slimcab.db")}",
                ["Security:DataProtectionKeysPath"] = Path.Combine(_tempDir, "keys"),
                ["Security:RequireSecureCookies"] = "false",
                ["Branding:CustomCssPath"] = Path.Combine(_tempDir, "custom.css"),
                ["Auth:Mode"] = "Local",
                ["Feeds:AllowAnonymous"] = "false",
                ["Feeds:ReadOnlyToken"] = string.Empty,
                ["Seed:SampleData"] = "false",
                ["Seed:EnableSampleDataUi"] = "false"
            };

            if (_extraConfig is not null)
            {
                foreach (var kv in _extraConfig)
                {
                    overrides[kv.Key] = kv.Value;
                }
            }

            config.AddInMemoryCollection(overrides);
        });
    }

    public async Task InitializeAsync()
    {
        // Trigger startup & DatabaseInitializer.InitializeAsync().
        using var bootClient = CreateNoRedirectClient();
        _ = Services;

        if (!_initializeWithAdminAndData)
        {
            return;
        }

        using var scope = Services.CreateScope();
        var authService = scope.ServiceProvider.GetRequiredService<LocalAuthService>();
        var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
        var inboundService = scope.ServiceProvider.GetRequiredService<InboundIntegrationService>();

        var init = await authService.InitializeFirstAdminAsync(
            AdminUsername,
            "Fixture Admin",
            "fixture.admin@slimcab.local",
            AdminPassword);
        if (!init.Success)
        {
            throw new InvalidOperationException("Failed to initialize fixture admin: " + string.Join("; ", init.Errors));
        }

        await using var db = await dbFactory.CreateDbContextAsync();
        var admin = await db.AppUsers.Include(u => u.Team).FirstAsync(u => u.Username == AdminUsername);
        var team = await db.Teams.FirstAsync();

        var system = new ManagedSystem
        {
            Id = Guid.NewGuid(),
            Name = "Fixture ERP",
            Code = "FIX-ERP",
            OwnerTeamId = team.Id,
            Criticality = SystemCriticality.Critical,
            IsActive = true
        };
        db.ManagedSystems.Add(system);

        var now = DateTime.UtcNow;
        var change = new ChangeRequest
        {
            Id = Guid.NewGuid(),
            Title = SentinelTitle,
            Summary = SentinelSummary,
            RollbackNotes = SentinelRollback,
            SubmittingTeamId = team.Id,
            CreatedByUserId = admin.Id,
            Category = ChangeCategory.Normal,
            Status = ChangeStatus.Scheduled,
            PlannedStartUtc = now.AddDays(1),
            PlannedEndUtc = now.AddDays(1).AddHours(2),
            ImpactLevel = ImpactLevel.MaintenanceWindow,
            DowntimeMinutes = 60,
            RiskLevel = RiskLevel.High,
            RollbackCapability = RollbackCapability.ManualStepsRequired,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        change.AffectedSystems.Add(new ChangeAffectedSystem
        {
            ChangeRequestId = change.Id,
            ManagedSystemId = system.Id
        });
        db.ChangeRequests.Add(change);
        await db.SaveChangesAsync();

        SentinelChangeId = change.Id;

        var adminActor = new CurrentUserInfo(
            admin.Id,
            admin.Username,
            admin.DisplayName,
            admin.Email,
            admin.Role,
            admin.TeamId,
            admin.Team?.Name ?? string.Empty,
            IsLocalAccount: true);

        var keyResult = await inboundService.CreateKeyAsync(
            new CreateInboundApiKeyRequest(
                "Fixture Key",
                IntegrationImportMode.Draft,
                ChangeCategory.Normal,
                team.Id,
                system.Id,
                now.AddDays(30)),
            adminActor);
        if (!keyResult.Success || string.IsNullOrEmpty(keyResult.OneTimePlaintextKey))
        {
            throw new InvalidOperationException("Failed to create fixture inbound API key: " + keyResult.Error);
        }

        ValidInboundApiKey = keyResult.OneTimePlaintextKey;
    }

    public HttpClient CreateNoRedirectClient()
        => CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    public async Task<(string Token, string CookieHeader)> FetchAntiforgeryTokenAsync(HttpClient client, string pagePath)
    {
        var response = await client.GetAsync(pagePath);
        var html = await response.Content.ReadAsStringAsync();

        var match = RequestVerificationTokenRegex().Match(html);
        if (!match.Success)
        {
            throw new InvalidOperationException($"Could not find __RequestVerificationToken on '{pagePath}' (HTTP {(int)response.StatusCode}).");
        }

        var cookies = response.Headers.TryGetValues("Set-Cookie", out var setCookies)
            ? setCookies.Select(c => c.Split(';', 2)[0]).ToList()
            : [];

        return (match.Groups[1].Value, string.Join("; ", cookies));
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();

        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (IOException)
        {
            // Ignore transient Windows file lock during test cleanup.
        }
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex RequestVerificationTokenRegex();
}

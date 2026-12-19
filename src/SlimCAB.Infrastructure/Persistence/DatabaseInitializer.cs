using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Common;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Infrastructure.Persistence;

/// <summary>
/// Provides UTC timestamps from the system clock.
/// </summary>
public sealed class SystemDateTimeProvider : IDateTimeProvider
{
    public DateTime UtcNow => DateTime.UtcNow;
}

/// <summary>
/// Append-only audit event writer that snapshots actor identity and emits structured SIEM logs.
/// </summary>
public sealed class AuditWriter : IAuditWriter
{
    private readonly IDateTimeProvider _clock;
    private readonly ILogger<AuditWriter>? _logger;
    private readonly IHttpContextAccessor? _httpContextAccessor;

    public AuditWriter(
        IDateTimeProvider clock,
        ILogger<AuditWriter>? logger = null,
        IHttpContextAccessor? httpContextAccessor = null)
    {
        _clock = clock;
        _logger = logger;
        _httpContextAccessor = httpContextAccessor;
    }

    public void Record(
        IAppDbContext db,
        AuditEventType eventType,
        string entityType,
        Guid entityId,
        CurrentUserInfo actor,
        string summary,
        Guid? changeRequestId = null,
        object? details = null,
        Guid? cabMeetingId = null)
    {
        var occurredAt = _clock.UtcNow;
        var detailsJson = details is null ? string.Empty : JsonSerializer.Serialize(details);
        db.AuditEvents.Add(new AuditEvent
        {
            Id = Guid.NewGuid(),
            ChangeRequestId = changeRequestId,
            EntityType = entityType,
            EntityId = entityId,
            OccurredAtUtc = occurredAt,
            ActorUserId = actor.UserId,
            ActorDisplayName = actor.DisplayName,
            ActorTeamName = actor.TeamName,
            EventType = eventType,
            Summary = summary,
            DetailsJson = detailsJson,
            CabMeetingId = cabMeetingId
        });

        var httpContext = _httpContextAccessor?.HttpContext;
        var clientIp = httpContext?.Connection.RemoteIpAddress?.ToString() ?? string.Empty;
        var traceId = Activity.Current?.Id ?? httpContext?.TraceIdentifier ?? string.Empty;

        _logger?.LogInformation(
            "AUDIT {EventType} Entity={EntityType}:{EntityId} Actor={Actor} Team={Team} ClientIp={ClientIp} TraceId={TraceId} Summary={Summary}",
            eventType,
            entityType,
            entityId,
            SanitizeLogValue(actor.Username),
            SanitizeLogValue(actor.TeamName),
            SanitizeLogValue(clientIp),
            SanitizeLogValue(traceId),
            SanitizeLogValue(summary));
    }

    private static string SanitizeLogValue(string? value)
        => string.IsNullOrEmpty(value)
            ? string.Empty
            : value.Replace("\r", " ", StringComparison.Ordinal)
                   .Replace("\n", " ", StringComparison.Ordinal);
}

/// <summary>
/// Authentication configuration options for Local and generic OpenID Connect modes.
/// </summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";
    public string Mode { get; set; } = "Local";
    public OidcSettings Oidc { get; set; } = new();
}

public sealed class OidcSettings
{
    public string Authority { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string[] Scopes { get; set; } = ["openid", "profile", "email"];
    public string NameClaimType { get; set; } = "name";
    public string EmailClaimType { get; set; } = "email";
    public string RoleClaimType { get; set; } = "groups";
    public string TeamClaimType { get; set; } = "department";
    public UserRole DefaultRole { get; set; } = UserRole.TeamMember;
    public Dictionary<string, UserRole> GroupToRoleMapping { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Applies pending database migrations, configures SQLite WAL mode, and seeds initial baseline data.
/// </summary>
public sealed class DatabaseInitializer
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;
    private readonly IOptions<DatabaseOptions> _dbOptions;
    private readonly IOptions<AuthOptions> _authOptions;
    private readonly ILogger<DatabaseInitializer> _logger;

    public DatabaseInitializer(
        IDbContextFactory<AppDbContext> dbFactory,
        IOptions<DatabaseOptions> dbOptions,
        IOptions<AuthOptions> authOptions,
        ILogger<DatabaseInitializer> logger)
    {
        _dbFactory = dbFactory;
        _dbOptions = dbOptions;
        _authOptions = authOptions;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (!ProviderDbContextFactory.IsPostgreSql(_dbOptions.Value.Provider))
        {
            var connBuilder = new SqliteConnectionStringBuilder(_dbOptions.Value.ConnectionString);
            if (!string.IsNullOrWhiteSpace(connBuilder.DataSource) && connBuilder.DataSource != ":memory:")
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(connBuilder.DataSource));
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }
            }
        }

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        await db.Database.MigrateAsync(cancellationToken);

        if (!ProviderDbContextFactory.IsPostgreSql(_dbOptions.Value.Provider))
        {
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken);
            await db.Database.ExecuteSqlRawAsync("PRAGMA busy_timeout=5000;", cancellationToken);
        }

        await SeedDefaultsAsync(db, cancellationToken);
    }

    private async Task SeedDefaultsAsync(AppDbContext db, CancellationToken ct)
    {
        if (!await db.Sites.AnyAsync(ct))
        {
            db.Sites.Add(new Site
            {
                Name = "All Sites (Global)",
                Code = "GLOBAL",
                IsGlobal = true,
                IsActive = true
            });
        }

        Team? defaultTeam = await db.Teams.FirstOrDefaultAsync(ct);
        if (defaultTeam is null)
        {
            defaultTeam = new Team
            {
                Name = "General IT",
                ShortCode = "IT",
                ColorHex = "#3B82F6",
                IsActive = true
            };
            db.Teams.Add(defaultTeam);
        }

        if (!await db.CommentSnippets.AnyAsync(ct))
        {
            db.CommentSnippets.AddRange(
                new CommentSnippet
                {
                    Label = "Notify Shift Lead",
                    Content = "Notify shift lead before starting execution.",
                    SortOrder = 10,
                    IsActive = true
                },
                new CommentSnippet
                {
                    Label = "Coordinate Dependent Team",
                    Content = "Coordinate timing with dependent system owners before rollout.",
                    SortOrder = 20,
                    IsActive = true
                },
                new CommentSnippet
                {
                    Label = "Confirm Maintenance Window",
                    Content = "Confirm maintenance window and user communication prior to start.",
                    SortOrder = 30,
                    IsActive = true
                },
                new CommentSnippet
                {
                    Label = "Verify Backup",
                    Content = "Verify recent backup and rollback readiness before execution.",
                    SortOrder = 40,
                    IsActive = true
                });
        }

        if (!await db.AppUsers.AnyAsync(u => u.Username == SlimCAB.Application.Features.Admin.UserAdminService.SystemIntegrationUsername, ct))
        {
            db.AppUsers.Add(new AppUser
            {
                ExternalSubject = "system:external-integration",
                Username = SlimCAB.Application.Features.Admin.UserAdminService.SystemIntegrationUsername,
                DisplayName = "External Integration",
                Email = string.Empty,
                Role = UserRole.Viewer,
                TeamId = null,
                IsLocalAccount = false,
                PasswordHash = string.Empty,
                MustChangePassword = false,
                SecurityStamp = Guid.NewGuid().ToString("N"),
                IsActive = false,
                CreatedAtUtc = DateTime.UtcNow
            });
        }

        await db.SaveChangesAsync(ct);
    }
}

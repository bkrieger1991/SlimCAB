using SlimCAB.Domain.Enums;

namespace SlimCAB.Domain.Entities;

/// <summary>
/// Configured read-only connection to an external source control or issue tracking platform.
/// </summary>
public class ExternalIntegration
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public ExternalProviderType ProviderType { get; set; } = ExternalProviderType.GitHub;
    public string BaseUrl { get; set; } = string.Empty;

    public ExternalAuthMode AuthMode { get; set; } = ExternalAuthMode.BearerToken;
    public string AuthUsername { get; set; } = string.Empty;
    public string EncryptedToken { get; set; } = string.Empty;
    public string MaskedTokenHint { get; set; } = string.Empty;

    public string ScopeFilter { get; set; } = string.Empty;
    public string LabelMarkersCsv { get; set; } = string.Empty;
    public string TitleMarkersCsv { get; set; } = string.Empty;
    public string BodyMarkersCsv { get; set; } = string.Empty;

    public int LookbackDays { get; set; } = 14;
    public bool IncludeDraftPullRequests { get; set; }

    public IntegrationImportMode ImportMode { get; set; } = IntegrationImportMode.Draft;
    public ChangeCategory DefaultCategory { get; set; } = ChangeCategory.Normal;

    public Guid? DefaultTeamId { get; set; }
    public Team? DefaultTeam { get; set; }
    public Guid? DefaultManagedSystemId { get; set; }
    public ManagedSystem? DefaultManagedSystem { get; set; }

    public int PollingIntervalMinutes { get; set; } = 15;
    public bool IsActive { get; set; } = true;
    public bool IsAutoPaused { get; set; }
    public int ConsecutiveAuthFailures { get; set; }

    public DateTime? LastSyncedAtUtc { get; set; }
    public IntegrationSyncOutcome LastSyncOutcome { get; set; } = IntegrationSyncOutcome.NeverRun;
    public string LastSyncMessage { get; set; } = string.Empty;
    public int LastSyncImportedCount { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Scoped, revocable API key hashed at rest (SHA-256) authorizing inbound change ingestion from CI/CD pipelines or external tools.
/// </summary>
public class InboundApiKey
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string KeyPrefix { get; set; } = string.Empty;
    public string KeyHashSha256 { get; set; } = string.Empty;

    public IntegrationImportMode DefaultImportMode { get; set; } = IntegrationImportMode.Draft;
    public ChangeCategory DefaultCategory { get; set; } = ChangeCategory.Normal;

    public Guid? DefaultTeamId { get; set; }
    public Team? DefaultTeam { get; set; }
    public Guid? DefaultManagedSystemId { get; set; }
    public ManagedSystem? DefaultManagedSystem { get; set; }

    public DateTime? ExpiresAtUtc { get; set; }
    public bool IsActive { get; set; } = true;

    public DateTime? LastUsedAtUtc { get; set; }
    public int TotalIngestedCount { get; set; }

    public Guid CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

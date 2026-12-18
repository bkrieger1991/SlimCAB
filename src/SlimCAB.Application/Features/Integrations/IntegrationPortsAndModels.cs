using SlimCAB.Domain.Enums;

namespace SlimCAB.Application.Features.Integrations;

/// <summary>
/// Hardening and operational limits for outbound external change source integrations.
/// </summary>
public sealed class IntegrationSecurityOptions
{
    public const string SectionName = "Integrations";

    public bool AllowInsecureHttp { get; set; }
    public bool AllowLoopbackHosts { get; set; }
    public int RequestTimeoutSeconds { get; set; } = 15;
    public int MaxItemsPerSync { get; set; } = 100;
    public int ManualSyncCooldownSeconds { get; set; } = 30;
    public int AutoPauseAuthFailureThreshold { get; set; } = 3;
}

/// <summary>
/// Encrypts and decrypts external API credentials at rest using ASP.NET Core Data Protection.
/// </summary>
public interface ITokenProtector
{
    string Protect(string plaintext);
    string Unprotect(string ciphertext);
    string BuildMaskedHint(string plaintext);
}

/// <summary>
/// Validates configured integration base URLs against HTTPS and SSRF policy rules.
/// </summary>
public interface IExternalUrlValidator
{
    (bool IsValid, string? Error) ValidateBaseUrl(string? rawUrl);
}

/// <summary>
/// Runtime connection parameters passed to a provider adapter during discovery or preview.
/// </summary>
public sealed record ExternalConnectionContext(
    Guid? IntegrationId,
    string Name,
    ExternalProviderType ProviderType,
    string BaseUrl,
    ExternalAuthMode AuthMode,
    string AuthUsername,
    string PlaintextToken,
    string ScopeFilter,
    IReadOnlyList<string> LabelMarkers,
    IReadOnlyList<string> TitleMarkers,
    IReadOnlyList<string> BodyMarkers,
    int LookbackDays,
    bool IncludeDraftPullRequests,
    DateTime CutoffUtc,
    int MaxResults);

/// <summary>
/// Normalized external pull request or issue candidate returned by a provider adapter.
/// </summary>
public sealed record ExternalRawItem(
    string ExternalItemId,
    string DisplayKey,
    string Title,
    string Description,
    string WebUrl,
    string ExternalStatus,
    bool IsDraft,
    IReadOnlyList<string> Labels,
    string AuthorEmail,
    string AuthorUsername,
    string AuthorDisplayName,
    DateTime UpdatedAtUtc);

/// <summary>
/// Outcome of querying an external provider API.
/// </summary>
public sealed record ExternalFetchOutcome(
    bool Success,
    bool IsAuthFailure,
    int? HttpStatusCode,
    string? ErrorMessage,
    IReadOnlyList<ExternalRawItem> Items)
{
    public static ExternalFetchOutcome Ok(IReadOnlyList<ExternalRawItem> items)
        => new(true, false, 200, null, items);

    public static ExternalFetchOutcome Fail(string error, int? statusCode = null, bool isAuthFailure = false)
        => new(false, isAuthFailure, statusCode, error, []);
}

/// <summary>
/// Modular read-only adapter contract for an external source control or ticket platform.
/// </summary>
public interface IExternalChangeSource
{
    ExternalProviderType ProviderType { get; }

    Task<ExternalFetchOutcome> FetchItemsAsync(
        ExternalConnectionContext context,
        CancellationToken ct = default);
}

/// <summary>
/// Safe UI projection of an external integration connection (never exposes raw or encrypted token material).
/// </summary>
public sealed record ExternalIntegrationDto(
    Guid Id,
    string Name,
    ExternalProviderType ProviderType,
    string BaseUrl,
    ExternalAuthMode AuthMode,
    string AuthUsername,
    bool HasStoredToken,
    string MaskedTokenHint,
    string ScopeFilter,
    string LabelMarkersCsv,
    string TitleMarkersCsv,
    string BodyMarkersCsv,
    int LookbackDays,
    bool IncludeDraftPullRequests,
    IntegrationImportMode ImportMode,
    ChangeCategory DefaultCategory,
    Guid? DefaultTeamId,
    string DefaultTeamName,
    Guid? DefaultManagedSystemId,
    string DefaultManagedSystemCode,
    int PollingIntervalMinutes,
    bool IsActive,
    bool IsAutoPaused,
    int ConsecutiveAuthFailures,
    DateTime? LastSyncedAtUtc,
    IntegrationSyncOutcome LastSyncOutcome,
    string LastSyncMessage,
    int LastSyncImportedCount);

public sealed record UpsertExternalIntegrationRequest(
    Guid? Id,
    string Name,
    ExternalProviderType ProviderType,
    string BaseUrl,
    ExternalAuthMode AuthMode,
    string AuthUsername,
    string? NewPlaintextToken,
    string ScopeFilter,
    string LabelMarkersCsv,
    string TitleMarkersCsv,
    string BodyMarkersCsv,
    int LookbackDays,
    bool IncludeDraftPullRequests,
    IntegrationImportMode ImportMode,
    ChangeCategory DefaultCategory,
    Guid? DefaultTeamId,
    Guid? DefaultManagedSystemId,
    int PollingIntervalMinutes,
    bool IsActive);

public sealed record PreviewExternalIntegrationRequest(
    Guid? ExistingIntegrationId,
    string Name,
    ExternalProviderType ProviderType,
    string BaseUrl,
    ExternalAuthMode AuthMode,
    string AuthUsername,
    string? UnsavedPlaintextToken,
    string ScopeFilter,
    string LabelMarkersCsv,
    string TitleMarkersCsv,
    string BodyMarkersCsv,
    int LookbackDays,
    bool IncludeDraftPullRequests,
    IntegrationImportMode ImportMode,
    ChangeCategory DefaultCategory,
    Guid? DefaultTeamId,
    Guid? DefaultManagedSystemId);

public sealed record ExternalMatchPreviewItemDto(
    string ExternalItemId,
    string DisplayKey,
    string FormattedTitle,
    string WebUrl,
    string ExternalStatus,
    IReadOnlyList<string> MatchedMarkers,
    Guid? ResolvedTeamId,
    string ResolvedTeamName,
    IReadOnlyList<string> ResolvedSystemCodes,
    string RoutingSource,
    ChangeStatus EffectiveTargetStatus,
    bool AlreadyImportedOrLinked,
    Guid? ExistingChangeId);

public sealed record ExternalPreviewResultDto(
    bool ConnectionSucceeded,
    string Message,
    long ElapsedMs,
    int TotalFetchedCount,
    int MatchedCount,
    IReadOnlyList<ExternalMatchPreviewItemDto> Matches);

public sealed record IntegrationSyncRunResult(
    Guid IntegrationId,
    string IntegrationName,
    bool Succeeded,
    bool WasSkippedBusyOrCooldown,
    bool AutoPaused,
    int ImportedCount,
    int UpdatedStatusCount,
    int AlreadyKnownCount,
    string Message);

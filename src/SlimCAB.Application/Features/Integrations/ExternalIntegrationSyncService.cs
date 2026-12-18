using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Admin;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;

namespace SlimCAB.Application.Features.Integrations;

/// <summary>
/// Process-wide concurrency locks and manual cooldown tracking across Blazor circuits and background polling.
/// </summary>
public sealed class ExternalSyncConcurrencyGate
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();
    private readonly ConcurrentDictionary<Guid, DateTime> _lastManualTriggerUtc = new();

    public SemaphoreSlim GetLock(Guid integrationId)
        => _locks.GetOrAdd(integrationId, _ => new SemaphoreSlim(1, 1));

    public bool TryCheckAndRecordManualTrigger(Guid integrationId, DateTime nowUtc, int cooldownSeconds, out int remainingSeconds)
    {
        remainingSeconds = 0;
        if (cooldownSeconds <= 0)
        {
            _lastManualTriggerUtc[integrationId] = nowUtc;
            return true;
        }

        if (_lastManualTriggerUtc.TryGetValue(integrationId, out var lastUtc))
        {
            var elapsed = (nowUtc - lastUtc).TotalSeconds;
            if (elapsed < cooldownSeconds)
            {
                remainingSeconds = Math.Max(1, (int)Math.Ceiling(cooldownSeconds - elapsed));
                return false;
            }
        }

        _lastManualTriggerUtc[integrationId] = nowUtc;
        return true;
    }
}

/// <summary>
/// Coordinates read-only external change discovery, dry-run previews, routing cascades, idempotency, and lockout protection.
/// </summary>
public sealed class ExternalIntegrationSyncService
{
    private readonly IAppDbContextFactory _dbFactory;
    private readonly IReadOnlyDictionary<ExternalProviderType, IExternalChangeSource> _sources;
    private readonly ITokenProtector _tokenProtector;
    private readonly IExternalUrlValidator _urlValidator;
    private readonly ExternalMarkerMatcher _markerMatcher;
    private readonly UrlPatternMatcher _urlMatcher;
    private readonly ChangeStateMachine _stateMachine;
    private readonly IAuditWriter _auditWriter;
    private readonly IDateTimeProvider _clock;
    private readonly ExternalSyncConcurrencyGate _gate;
    private readonly IntegrationSecurityOptions _options;

    public ExternalIntegrationSyncService(
        IAppDbContextFactory dbFactory,
        IEnumerable<IExternalChangeSource> sources,
        ITokenProtector tokenProtector,
        IExternalUrlValidator urlValidator,
        ExternalMarkerMatcher markerMatcher,
        UrlPatternMatcher urlMatcher,
        ChangeStateMachine stateMachine,
        IAuditWriter auditWriter,
        IDateTimeProvider clock,
        ExternalSyncConcurrencyGate gate,
        IOptions<IntegrationSecurityOptions>? options = null)
    {
        _dbFactory = dbFactory;
        _sources = sources.ToDictionary(s => s.ProviderType);
        _tokenProtector = tokenProtector;
        _urlValidator = urlValidator;
        _markerMatcher = markerMatcher;
        _urlMatcher = urlMatcher;
        _stateMachine = stateMachine;
        _auditWriter = auditWriter;
        _clock = clock;
        _gate = gate;
        _options = options?.Value ?? new IntegrationSecurityOptions();
    }

    public async Task<ExternalPreviewResultDto> TestAndPreviewAsync(
        PreviewExternalIntegrationRequest request,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.Admin)
        {
            return new ExternalPreviewResultDto(false, "Only administrators can test integration credentials.", 0, 0, 0, []);
        }

        var (urlValid, urlError) = _urlValidator.ValidateBaseUrl(request.BaseUrl);
        if (!urlValid)
        {
            return new ExternalPreviewResultDto(false, urlError ?? "Invalid base URL.", 0, 0, 0, []);
        }

        var labelMarkers = ExternalMarkerMatcher.ParseMarkerCsv(request.LabelMarkersCsv);
        var titleMarkers = ExternalMarkerMatcher.ParseMarkerCsv(request.TitleMarkersCsv);
        var bodyMarkers = ExternalMarkerMatcher.ParseMarkerCsv(request.BodyMarkersCsv);

        if (labelMarkers.Count == 0 && titleMarkers.Count == 0 && bodyMarkers.Count == 0)
        {
            return new ExternalPreviewResultDto(false, "Enter at least one label, title, or body marker to preview matches.", 0, 0, 0, []);
        }

        if (!_sources.TryGetValue(request.ProviderType, out var source))
        {
            return new ExternalPreviewResultDto(false, $"No provider adapter registered for {request.ProviderType}.", 0, 0, 0, []);
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        string plaintextToken;
        if (!string.IsNullOrWhiteSpace(request.UnsavedPlaintextToken))
        {
            plaintextToken = request.UnsavedPlaintextToken.Trim();
        }
        else if (request.ExistingIntegrationId.HasValue)
        {
            var stored = await db.ExternalIntegrations.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == request.ExistingIntegrationId.Value, ct);
            if (stored is null || string.IsNullOrEmpty(stored.EncryptedToken))
            {
                return new ExternalPreviewResultDto(false, "No stored API token found. Enter a token to test.", 0, 0, 0, []);
            }

            try
            {
                plaintextToken = _tokenProtector.Unprotect(stored.EncryptedToken);
            }
            catch
            {
                return new ExternalPreviewResultDto(false, "Stored API token could not be decrypted. Enter a new token.", 0, 0, 0, []);
            }
        }
        else
        {
            return new ExternalPreviewResultDto(false, "Enter an API token to test the connection.", 0, 0, 0, []);
        }

        var lookbackDays = Math.Clamp(request.LookbackDays, 1, 365);
        var now = _clock.UtcNow;
        var connCtx = new ExternalConnectionContext(
            request.ExistingIntegrationId,
            string.IsNullOrWhiteSpace(request.Name) ? "Preview" : request.Name.Trim(),
            request.ProviderType,
            request.BaseUrl.Trim().TrimEnd('/'),
            request.AuthMode,
            (request.AuthUsername ?? string.Empty).Trim(),
            plaintextToken,
            (request.ScopeFilter ?? string.Empty).Trim(),
            labelMarkers,
            titleMarkers,
            bodyMarkers,
            lookbackDays,
            request.IncludeDraftPullRequests,
            now.AddDays(-lookbackDays),
            _options.MaxItemsPerSync);

        var sw = Stopwatch.StartNew();
        var outcome = await source.FetchItemsAsync(connCtx, ct);
        sw.Stop();

        if (!outcome.Success)
        {
            return new ExternalPreviewResultDto(
                false,
                outcome.ErrorMessage ?? "Connection test failed.",
                sw.ElapsedMilliseconds,
                0,
                0,
                []);
        }

        var routingCatalog = await LoadRoutingCatalogAsync(db, request.ExistingIntegrationId, ct);
        var previewMatches = new List<ExternalMatchPreviewItemDto>();

        foreach (var raw in outcome.Items)
        {
            if (raw.IsDraft && !request.IncludeDraftPullRequests)
            {
                continue;
            }

            if (raw.UpdatedAtUtc < connCtx.CutoffUtc)
            {
                continue;
            }

            var cleanBody = ExternalMarkerMatcher.ConvertAdfOrPlainText(raw.Description);
            var eval = _markerMatcher.Evaluate(
                raw.Labels,
                raw.Title,
                cleanBody,
                request.LabelMarkersCsv,
                request.TitleMarkersCsv,
                request.BodyMarkersCsv);

            if (!eval.IsMatch)
            {
                continue;
            }

            var resolution = ResolveRouting(
                raw,
                eval,
                request.DefaultTeamId,
                request.DefaultManagedSystemId,
                request.ImportMode,
                request.DefaultCategory,
                routingCatalog);

            var existingChangeId = FindExistingChangeId(request.ExistingIntegrationId, raw, routingCatalog);

            previewMatches.Add(new ExternalMatchPreviewItemDto(
                raw.ExternalItemId,
                raw.DisplayKey,
                resolution.FormattedTitle,
                raw.WebUrl,
                raw.ExternalStatus,
                eval.MatchedReasons,
                resolution.TeamId,
                resolution.TeamName,
                resolution.Systems.Select(s => s.Code).ToList(),
                resolution.RoutingSource,
                resolution.TargetStatus,
                existingChangeId.HasValue,
                existingChangeId));
        }

        var message = $"Connected in {sw.ElapsedMilliseconds} ms. Scanned {outcome.Items.Count} item(s); {previewMatches.Count} matched configured markers.";
        return new ExternalPreviewResultDto(
            true,
            message,
            sw.ElapsedMilliseconds,
            outcome.Items.Count,
            previewMatches.Count,
            previewMatches);
    }

    public async Task<IReadOnlyList<IntegrationSyncRunResult>> SyncAllManualAsync(
        CurrentUserInfo actor,
        bool bypassCooldown = false,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.TeamMember)
        {
            return [];
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var activeIds = await db.ExternalIntegrations.AsNoTracking()
            .Where(x => x.IsActive && !x.IsAutoPaused)
            .OrderBy(x => x.Name)
            .Select(x => x.Id)
            .ToListAsync(ct);

        var results = new List<IntegrationSyncRunResult>(activeIds.Count);
        foreach (var id in activeIds)
        {
            results.Add(await SyncConnectionAsync(id, actor, isManualTrigger: true, bypassCooldown: bypassCooldown, ct: ct));
        }

        return results;
    }

    public async Task<IReadOnlyList<IntegrationSyncRunResult>> PollDueIntegrationsAsync(CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var candidates = await db.ExternalIntegrations.AsNoTracking()
            .Where(x => x.IsActive && !x.IsAutoPaused && x.PollingIntervalMinutes > 0)
            .ToListAsync(ct);

        var dueIds = candidates
            .Where(x => !x.LastSyncedAtUtc.HasValue
                || x.LastSyncedAtUtc.Value.AddMinutes(x.PollingIntervalMinutes) <= now)
            .Select(x => x.Id)
            .ToList();

        var results = new List<IntegrationSyncRunResult>(dueIds.Count);
        foreach (var id in dueIds)
        {
            results.Add(await SyncConnectionAsync(id, triggeredBy: null, isManualTrigger: false, bypassCooldown: true, ct: ct));
        }

        return results;
    }

    public async Task<IntegrationSyncRunResult> SyncConnectionAsync(
        Guid integrationId,
        CurrentUserInfo? triggeredBy,
        bool isManualTrigger,
        bool bypassCooldown = false,
        CancellationToken ct = default)
    {
        if (isManualTrigger && triggeredBy is not null && triggeredBy.Role < UserRole.TeamMember)
        {
            return new IntegrationSyncRunResult(integrationId, string.Empty, false, false, false, 0, 0, 0, "Insufficient permissions to trigger sync.");
        }

        var now = _clock.UtcNow;
        if (isManualTrigger && !bypassCooldown)
        {
            if (!_gate.TryCheckAndRecordManualTrigger(integrationId, now, _options.ManualSyncCooldownSeconds, out var remainingSeconds))
            {
                return new IntegrationSyncRunResult(
                    integrationId,
                    string.Empty,
                    true,
                    WasSkippedBusyOrCooldown: true,
                    AutoPaused: false,
                    ImportedCount: 0,
                    UpdatedStatusCount: 0,
                    AlreadyKnownCount: 0,
                    $"Recently synced. Wait {remainingSeconds}s before triggering another manual sync.");
            }
        }

        var sem = _gate.GetLock(integrationId);
        if (!await sem.WaitAsync(0, ct))
        {
            return new IntegrationSyncRunResult(
                integrationId,
                string.Empty,
                true,
                WasSkippedBusyOrCooldown: true,
                AutoPaused: false,
                ImportedCount: 0,
                UpdatedStatusCount: 0,
                AlreadyKnownCount: 0,
                "Synchronization is already running for this integration.");
        }

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(ct);
            var integration = await db.ExternalIntegrations.FirstOrDefaultAsync(x => x.Id == integrationId, ct);
            if (integration is null || !integration.IsActive)
            {
                return new IntegrationSyncRunResult(integrationId, string.Empty, false, false, false, 0, 0, 0, "Integration not found or inactive.");
            }

            if (integration.IsAutoPaused)
            {
                return new IntegrationSyncRunResult(
                    integration.Id,
                    integration.Name,
                    false,
                    false,
                    AutoPaused: true,
                    0,
                    0,
                    0,
                    "Integration is auto-paused due to repeated authentication errors.");
            }

            var (urlValid, urlError) = _urlValidator.ValidateBaseUrl(integration.BaseUrl);
            if (!urlValid)
            {
                integration.LastSyncedAtUtc = now;
                integration.LastSyncOutcome = IntegrationSyncOutcome.Failed;
                integration.LastSyncMessage = urlError ?? "Invalid base URL.";
                await db.SaveChangesAsync(ct);
                return new IntegrationSyncRunResult(integration.Id, integration.Name, false, false, false, 0, 0, 0, integration.LastSyncMessage);
            }

            if (!_sources.TryGetValue(integration.ProviderType, out var source))
            {
                return new IntegrationSyncRunResult(integration.Id, integration.Name, false, false, false, 0, 0, 0, $"No adapter registered for {integration.ProviderType}.");
            }

            string plaintextToken;
            try
            {
                plaintextToken = _tokenProtector.Unprotect(integration.EncryptedToken);
            }
            catch
            {
                integration.LastSyncedAtUtc = now;
                integration.LastSyncOutcome = IntegrationSyncOutcome.Failed;
                integration.LastSyncMessage = "Stored API token could not be decrypted with current Data Protection keys.";
                await db.SaveChangesAsync(ct);
                return new IntegrationSyncRunResult(integration.Id, integration.Name, false, false, false, 0, 0, 0, integration.LastSyncMessage);
            }

            var lookbackDays = Math.Clamp(integration.LookbackDays, 1, 365);
            var connCtx = new ExternalConnectionContext(
                integration.Id,
                integration.Name,
                integration.ProviderType,
                integration.BaseUrl.Trim().TrimEnd('/'),
                integration.AuthMode,
                integration.AuthUsername,
                plaintextToken,
                integration.ScopeFilter,
                ExternalMarkerMatcher.ParseMarkerCsv(integration.LabelMarkersCsv),
                ExternalMarkerMatcher.ParseMarkerCsv(integration.TitleMarkersCsv),
                ExternalMarkerMatcher.ParseMarkerCsv(integration.BodyMarkersCsv),
                lookbackDays,
                integration.IncludeDraftPullRequests,
                now.AddDays(-lookbackDays),
                _options.MaxItemsPerSync);

            var outcome = await source.FetchItemsAsync(connCtx, ct);
            var syncCompletedAt = _clock.UtcNow;
            var systemUser = await EnsureSystemIntegrationUserAsync(db, syncCompletedAt, ct);
            var effectiveAuditActor = triggeredBy ?? new CurrentUserInfo(
                systemUser.Id,
                systemUser.Username,
                $"External Integration ({integration.Name})",
                string.Empty,
                UserRole.Admin,
                null,
                string.Empty);

            if (!outcome.Success)
            {
                integration.LastSyncedAtUtc = syncCompletedAt;
                integration.LastSyncImportedCount = 0;

                if (outcome.IsAuthFailure)
                {
                    integration.ConsecutiveAuthFailures++;
                    if (integration.ConsecutiveAuthFailures >= _options.AutoPauseAuthFailureThreshold)
                    {
                        integration.IsAutoPaused = true;
                        integration.LastSyncOutcome = IntegrationSyncOutcome.AutoPausedAuthError;
                        integration.LastSyncMessage =
                            $"Auto-paused after {integration.ConsecutiveAuthFailures} consecutive authentication failures (HTTP {outcome.HttpStatusCode}). Rotate or verify credentials to resume.";

                        _auditWriter.Record(
                            db,
                            AuditEventType.IntegrationUpdated,
                            nameof(ExternalIntegration),
                            integration.Id,
                            effectiveAuditActor,
                            $"Auto-paused {integration.ProviderType} integration '{integration.Name}' after {integration.ConsecutiveAuthFailures} consecutive HTTP {outcome.HttpStatusCode} responses to prevent service-account lockout.");
                    }
                    else
                    {
                        integration.LastSyncOutcome = IntegrationSyncOutcome.Failed;
                        integration.LastSyncMessage =
                            $"{outcome.ErrorMessage ?? "Authentication failed"} ({integration.ConsecutiveAuthFailures}/{_options.AutoPauseAuthFailureThreshold} before auto-pause).";
                    }
                }
                else
                {
                    integration.LastSyncOutcome = IntegrationSyncOutcome.Failed;
                    integration.LastSyncMessage = outcome.ErrorMessage ?? "Synchronization failed.";
                }

                await db.SaveChangesAsync(ct);
                return new IntegrationSyncRunResult(
                    integration.Id,
                    integration.Name,
                    false,
                    false,
                    integration.IsAutoPaused,
                    0,
                    0,
                    0,
                    integration.LastSyncMessage);
            }

            var catalog = await LoadRoutingCatalogAsync(db, integration.Id, ct);
            var importedCount = 0;
            var updatedStatusCount = 0;
            var alreadyKnownCount = 0;
            var matchedCount = 0;

            foreach (var raw in outcome.Items)
            {
                if (raw.IsDraft && !integration.IncludeDraftPullRequests)
                {
                    continue;
                }

                if (raw.UpdatedAtUtc < connCtx.CutoffUtc)
                {
                    continue;
                }

                var cleanBody = ExternalMarkerMatcher.ConvertAdfOrPlainText(raw.Description);
                var eval = _markerMatcher.Evaluate(
                    raw.Labels,
                    raw.Title,
                    cleanBody,
                    integration.LabelMarkersCsv,
                    integration.TitleMarkersCsv,
                    integration.BodyMarkersCsv);

                if (!eval.IsMatch)
                {
                    continue;
                }

                matchedCount++;

                // 1. Check direct ExternalItemId match on this integration
                if (catalog.ExistingByExternalId.TryGetValue(raw.ExternalItemId, out var existingByExtId))
                {
                    alreadyKnownCount++;
                    if (!string.Equals(existingByExtId.ExternalStatus, raw.ExternalStatus, StringComparison.Ordinal))
                    {
                        var tracked = await db.ChangeRequests.FirstOrDefaultAsync(c => c.Id == existingByExtId.Id, ct);
                        if (tracked is not null)
                        {
                            tracked.ExternalStatus = Truncate(raw.ExternalStatus, 80);
                            updatedStatusCount++;
                        }
                    }

                    continue;
                }

                // 2. Check existing manual change by normalized ReferenceLink URL
                var normalizedWebUrl = NormalizeUrl(raw.WebUrl);
                if (normalizedWebUrl.Length > 0 && catalog.ExistingByNormalizedUrl.TryGetValue(normalizedWebUrl, out var existingByUrlId))
                {
                    alreadyKnownCount++;
                    var tracked = await db.ChangeRequests.FirstOrDefaultAsync(c => c.Id == existingByUrlId, ct);
                    if (tracked is not null)
                    {
                        if (!tracked.ExternalIntegrationId.HasValue)
                        {
                            tracked.ExternalIntegrationId = integration.Id;
                            tracked.ExternalItemId = Truncate(raw.ExternalItemId, 200);
                            tracked.ExternalDisplayKey = Truncate(raw.DisplayKey, 80);
                        }

                        if (!string.Equals(tracked.ExternalStatus, raw.ExternalStatus, StringComparison.Ordinal))
                        {
                            tracked.ExternalStatus = Truncate(raw.ExternalStatus, 80);
                            updatedStatusCount++;
                        }
                    }

                    catalog.ExistingByExternalId[raw.ExternalItemId] = new ExistingExternalChangeRef(existingByUrlId, raw.ExternalStatus);
                    continue;
                }

                // 3. Resolve routing cascade, Four-Eyes author, and target status
                var resolution = ResolveRouting(
                    raw,
                    eval,
                    integration.DefaultTeamId,
                    integration.DefaultManagedSystemId,
                    integration.ImportMode,
                    integration.DefaultCategory,
                    catalog);

                var createdByUserId = resolution.MatchedAuthorUser?.Id ?? systemUser.Id;
                var newChange = new ChangeRequest
                {
                    Id = Guid.NewGuid(),
                    Title = resolution.FormattedTitle,
                    Summary = ExternalMarkerMatcher.NormalizeDescription(cleanBody, raw.DisplayKey),
                    SubmittingTeamId = resolution.TeamId,
                    Category = integration.DefaultCategory,
                    Status = resolution.TargetStatus,
                    ImpactLevel = ImpactLevel.None,
                    DowntimeMinutes = 0,
                    RiskLevel = RiskLevel.Low,
                    TestStatus = TestStatus.TestedOnStaging,
                    RollbackCapability = RollbackCapability.AutomatedOrSimple,
                    ExternalIntegrationId = integration.Id,
                    ExternalItemId = Truncate(raw.ExternalItemId, 200),
                    ExternalDisplayKey = Truncate(raw.DisplayKey, 80),
                    ExternalStatus = Truncate(raw.ExternalStatus, 80),
                    CreatedByUserId = createdByUserId,
                    CreatedAtUtc = syncCompletedAt,
                    UpdatedAtUtc = syncCompletedAt
                };

                foreach (var sys in resolution.Systems)
                {
                    newChange.AffectedSystems.Add(new ChangeAffectedSystem
                    {
                        ChangeRequestId = newChange.Id,
                        ManagedSystemId = sys.Id
                    });
                }

                if (!string.IsNullOrWhiteSpace(raw.WebUrl) && UrlSafetyValidator.IsSafeHttpUrl(raw.WebUrl))
                {
                    newChange.ReferenceLinks.Add(new ChangeReferenceLink
                    {
                        Id = Guid.NewGuid(),
                        ChangeRequestId = newChange.Id,
                        Url = Truncate(raw.WebUrl.Trim(), 1000),
                        Label = Truncate(resolution.ReferenceLinkLabel, 200)
                    });
                }

                db.ChangeRequests.Add(newChange);

                var systemSummary = resolution.Systems.Count > 0
                    ? string.Join(", ", resolution.Systems.Select(s => s.Code))
                    : "Unassigned";
                var teamSummary = string.IsNullOrWhiteSpace(resolution.TeamName) ? "Unassigned" : resolution.TeamName;

                _auditWriter.Record(
                    db,
                    AuditEventType.ExternalChangeImported,
                    nameof(ChangeRequest),
                    newChange.Id,
                    effectiveAuditActor,
                    $"Imported {raw.DisplayKey} from {integration.ProviderType} '{integration.Name}' as {newChange.Status} (Team: {teamSummary}, Systems: {systemSummary})",
                    changeRequestId: newChange.Id,
                    details: new
                    {
                        IntegrationId = integration.Id,
                        IntegrationName = integration.Name,
                        Provider = integration.ProviderType.ToString(),
                        raw.ExternalItemId,
                        raw.DisplayKey,
                        raw.WebUrl,
                        MatchedMarkers = eval.MatchedReasons,
                        resolution.RoutingSource,
                        Trigger = isManualTrigger ? "ManualSync" : "BackgroundPoll"
                    });

                catalog.ExistingByExternalId[raw.ExternalItemId] = new ExistingExternalChangeRef(newChange.Id, raw.ExternalStatus);
                if (normalizedWebUrl.Length > 0)
                {
                    catalog.ExistingByNormalizedUrl[normalizedWebUrl] = newChange.Id;
                }

                importedCount++;
            }

            integration.ConsecutiveAuthFailures = 0;
            integration.LastSyncedAtUtc = syncCompletedAt;
            integration.LastSyncOutcome = IntegrationSyncOutcome.Succeeded;
            integration.LastSyncImportedCount = importedCount;
            integration.LastSyncMessage =
                $"Scanned {outcome.Items.Count} item(s), matched {matchedCount}, imported {importedCount} new change(s).";

            await db.SaveChangesAsync(ct);

            return new IntegrationSyncRunResult(
                integration.Id,
                integration.Name,
                true,
                WasSkippedBusyOrCooldown: false,
                AutoPaused: false,
                importedCount,
                updatedStatusCount,
                alreadyKnownCount,
                integration.LastSyncMessage);
        }
        finally
        {
            sem.Release();
        }
    }

    private RoutingResolution ResolveRouting(
        ExternalRawItem raw,
        MarkerEvaluationResult eval,
        Guid? defaultTeamId,
        Guid? defaultManagedSystemId,
        IntegrationImportMode importMode,
        ChangeCategory defaultCategory,
        RoutingCatalogSnapshot catalog)
    {
        Guid? resolvedTeamId = null;
        var resolvedSystems = new List<ManagedSystem>();
        var routingReasons = new List<string>();

        // Always check author identity against AppUsers (for Four-Eyes CreatedByUserId + Step 2 team fallback)
        var matchedAuthor = MatchAuthorUser(raw, catalog.ActiveUsers);

        // Tier 1: Explicit ShortCode hint in marker (e.g., [CAB:ERP] or cab:ERP-CORE)
        if (eval.ExtractedCodeHints.Count > 0)
        {
            var matchedHintCodes = new List<string>();
            foreach (var hint in eval.ExtractedCodeHints)
            {
                if (catalog.SystemsByCode.TryGetValue(hint, out var hintedSys))
                {
                    if (resolvedSystems.All(s => s.Id != hintedSys.Id))
                    {
                        resolvedSystems.Add(hintedSys);
                        matchedHintCodes.Add(hintedSys.Code);
                    }
                }

                if (!resolvedTeamId.HasValue && catalog.TeamsByCode.TryGetValue(hint, out var hintedTeam))
                {
                    resolvedTeamId = hintedTeam.Id;
                    matchedHintCodes.Add(hintedTeam.ShortCode);
                }
            }

            if (!resolvedTeamId.HasValue && resolvedSystems.Count > 0 && catalog.TeamsById.ContainsKey(resolvedSystems[0].OwnerTeamId))
            {
                resolvedTeamId = resolvedSystems[0].OwnerTeamId;
            }

            if (matchedHintCodes.Count > 0)
            {
                routingReasons.Add($"Marker Hint ({string.Join(", ", matchedHintCodes.Distinct(StringComparer.OrdinalIgnoreCase))})");
            }
        }

        // Tier 2: Author Email / Username SSO match
        if (!resolvedTeamId.HasValue && matchedAuthor?.TeamId is { } authorTeamId && catalog.TeamsById.ContainsKey(authorTeamId))
        {
            resolvedTeamId = authorTeamId;
            var authorLabel = !string.IsNullOrWhiteSpace(matchedAuthor.Email) ? matchedAuthor.Email : matchedAuthor.Username;
            routingReasons.Add($"Author Match ({authorLabel})");
        }

        // Tier 3: URL Match Rules & optional integration defaults
        var urlMatch = _urlMatcher.Match(raw.WebUrl, catalog.UrlRules);
        var referenceLinkLabel = urlMatch is not null && !string.IsNullOrWhiteSpace(urlMatch.SuggestedLabel)
            ? urlMatch.SuggestedLabel
            : (!string.IsNullOrWhiteSpace(raw.DisplayKey) ? raw.DisplayKey : UrlPatternMatcher.BuildFallbackLabel(raw.WebUrl));

        if (resolvedSystems.Count == 0 && urlMatch is not null && catalog.SystemsById.TryGetValue(urlMatch.ManagedSystemId, out var ruleSys))
        {
            resolvedSystems.Add(ruleSys);
            if (!resolvedTeamId.HasValue && catalog.TeamsById.ContainsKey(ruleSys.OwnerTeamId))
            {
                resolvedTeamId = ruleSys.OwnerTeamId;
            }

            routingReasons.Add($"URL Match Rule ({ruleSys.Code})");
        }

        if (resolvedSystems.Count == 0 && defaultManagedSystemId.HasValue && catalog.SystemsById.TryGetValue(defaultManagedSystemId.Value, out var defaultSys))
        {
            resolvedSystems.Add(defaultSys);
            if (!resolvedTeamId.HasValue && catalog.TeamsById.ContainsKey(defaultSys.OwnerTeamId))
            {
                resolvedTeamId = defaultSys.OwnerTeamId;
            }

            routingReasons.Add($"Integration Default ({defaultSys.Code})");
        }

        if (!resolvedTeamId.HasValue && defaultTeamId.HasValue && catalog.TeamsById.TryGetValue(defaultTeamId.Value, out var defTeam))
        {
            resolvedTeamId = defTeam.Id;
            routingReasons.Add($"Integration Default ({defTeam.ShortCode})");
        }

        // Tier 4: Unassigned fallback
        var teamName = resolvedTeamId.HasValue && catalog.TeamsById.TryGetValue(resolvedTeamId.Value, out var resolvedTeam)
            ? resolvedTeam.Name
            : "Unassigned";

        var routingSource = routingReasons.Count > 0
            ? string.Join(" + ", routingReasons)
            : "Unassigned (Needs Team Claim)";

        var formattedTitle = ExternalMarkerMatcher.FormatImportedTitle(raw.DisplayKey, eval.CleanedTitle);
        var summary = ExternalMarkerMatcher.NormalizeDescription(raw.Description, raw.DisplayKey);

        // Determine target status (Draft vs Scheduled TBD with graceful fallback to Draft)
        var targetStatus = ChangeStatus.Draft;
        if (importMode == IntegrationImportMode.ScheduledTbd && resolvedTeamId.HasValue && resolvedSystems.Count > 0)
        {
            var highestCrit = resolvedSystems.Max(s => s.Criticality);
            var validation = _stateMachine.Validate(
                new ChangeValidationInput(
                    formattedTitle,
                    summary,
                    resolvedSystems.Select(s => s.Id).ToList(),
                    defaultCategory,
                    IsDraft: false,
                    PlannedStartUtc: null,
                    PlannedEndUtc: null,
                    ImpactLevel.None,
                    DowntimeMinutes: 0,
                    RiskLevel.Low,
                    RollbackCapability.AutomatedOrSimple,
                    RollbackNotes: string.Empty,
                    FreezeExceptionReason: string.Empty),
                highestCrit,
                hasHardFreezeConflict: false,
                dateOptional: true);

            if (validation.IsValid)
            {
                targetStatus = ChangeStatus.Scheduled;
            }
            else
            {
                routingSource += " [Fallback to Draft: Extended CAB details required]";
            }
        }

        return new RoutingResolution(
            resolvedTeamId,
            teamName,
            resolvedSystems,
            matchedAuthor,
            formattedTitle,
            referenceLinkLabel,
            routingSource,
            targetStatus);
    }

    private static AppUser? MatchAuthorUser(ExternalRawItem raw, IReadOnlyList<AppUser> activeUsers)
    {
        if (!string.IsNullOrWhiteSpace(raw.AuthorEmail))
        {
            var email = raw.AuthorEmail.Trim();
            var byEmail = activeUsers.FirstOrDefault(u =>
                !string.IsNullOrWhiteSpace(u.Email) && string.Equals(u.Email.Trim(), email, StringComparison.OrdinalIgnoreCase));
            if (byEmail is not null)
            {
                return byEmail;
            }
        }

        if (!string.IsNullOrWhiteSpace(raw.AuthorUsername))
        {
            var username = raw.AuthorUsername.Trim();
            var byUsername = activeUsers.FirstOrDefault(u =>
                string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(u.Email)
                    && u.Email.StartsWith(username + "@", StringComparison.OrdinalIgnoreCase)));
            if (byUsername is not null)
            {
                return byUsername;
            }
        }

        return null;
    }

    private static Guid? FindExistingChangeId(
        Guid? integrationId,
        ExternalRawItem raw,
        RoutingCatalogSnapshot catalog)
    {
        if (integrationId.HasValue && catalog.ExistingByExternalId.TryGetValue(raw.ExternalItemId, out var existingExt))
        {
            return existingExt.Id;
        }

        var normUrl = NormalizeUrl(raw.WebUrl);
        if (normUrl.Length > 0 && catalog.ExistingByNormalizedUrl.TryGetValue(normUrl, out var existingUrlId))
        {
            return existingUrlId;
        }

        return null;
    }

    private static async Task<RoutingCatalogSnapshot> LoadRoutingCatalogAsync(
        IAppDbContext db,
        Guid? integrationId,
        CancellationToken ct)
    {
        var teams = await db.Teams.AsNoTracking().Where(t => t.IsActive).ToListAsync(ct);
        var systems = await db.ManagedSystems.AsNoTracking().Where(s => s.IsActive).ToListAsync(ct);
        var urlRules = await db.UrlMatchRules.AsNoTracking().Where(r => r.IsActive).ToListAsync(ct);
        var users = await db.AppUsers.AsNoTracking()
            .Where(u => u.IsActive && u.Username != UserAdminService.SystemIntegrationUsername)
            .ToListAsync(ct);

        var existingByExtId = new Dictionary<string, ExistingExternalChangeRef>(StringComparer.Ordinal);
        if (integrationId.HasValue)
        {
            var extItems = await db.ChangeRequests.AsNoTracking()
                .Where(c => c.ExternalIntegrationId == integrationId.Value && c.ExternalItemId != null)
                .Select(c => new { c.Id, c.ExternalItemId, c.ExternalStatus })
                .ToListAsync(ct);

            foreach (var x in extItems)
            {
                existingByExtId[x.ExternalItemId!] = new ExistingExternalChangeRef(x.Id, x.ExternalStatus);
            }
        }

        var links = await db.ChangeReferenceLinks.AsNoTracking()
            .Select(l => new { l.ChangeRequestId, l.Url })
            .ToListAsync(ct);

        var existingByUrl = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in links)
        {
            var norm = NormalizeUrl(l.Url);
            if (norm.Length > 0 && !existingByUrl.ContainsKey(norm))
            {
                existingByUrl[norm] = l.ChangeRequestId;
            }
        }

        return new RoutingCatalogSnapshot(
            teams.ToDictionary(t => t.Id),
            teams.GroupBy(t => t.ShortCode, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase),
            systems.ToDictionary(s => s.Id),
            systems.GroupBy(s => s.Code, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase),
            urlRules,
            users,
            existingByExtId,
            existingByUrl);
    }

    public static async Task<AppUser> EnsureSystemIntegrationUserAsync(
        IAppDbContext db,
        DateTime nowUtc,
        CancellationToken ct = default)
    {
        var existing = await db.AppUsers.FirstOrDefaultAsync(
            u => u.Username == UserAdminService.SystemIntegrationUsername,
            ct);
        if (existing is not null)
        {
            return existing;
        }

        var sysUser = new AppUser
        {
            Id = Guid.NewGuid(),
            ExternalSubject = "system:external-integration",
            Username = UserAdminService.SystemIntegrationUsername,
            DisplayName = "External Integration",
            Email = string.Empty,
            Role = UserRole.Viewer,
            TeamId = null,
            IsLocalAccount = false,
            PasswordHash = string.Empty,
            MustChangePassword = false,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            IsActive = false,
            CreatedAtUtc = nowUtc
        };
        db.AppUsers.Add(sysUser);
        await db.SaveChangesAsync(ct);
        return sysUser;
    }

    public static string NormalizeUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return string.Empty;
        }

        var trimmed = rawUrl.Trim();
        var hashIdx = trimmed.IndexOf('#');
        if (hashIdx >= 0)
        {
            trimmed = trimmed[..hashIdx];
        }

        return trimmed.TrimEnd('/');
    }

    private static string Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= maxLen ? value : value[..maxLen];
    }

    private sealed record ExistingExternalChangeRef(Guid Id, string ExternalStatus);

    private sealed record RoutingCatalogSnapshot(
        Dictionary<Guid, Team> TeamsById,
        Dictionary<string, Team> TeamsByCode,
        Dictionary<Guid, ManagedSystem> SystemsById,
        Dictionary<string, ManagedSystem> SystemsByCode,
        IReadOnlyList<UrlMatchRule> UrlRules,
        IReadOnlyList<AppUser> ActiveUsers,
        Dictionary<string, ExistingExternalChangeRef> ExistingByExternalId,
        Dictionary<string, Guid> ExistingByNormalizedUrl);

    private sealed record RoutingResolution(
        Guid? TeamId,
        string TeamName,
        IReadOnlyList<ManagedSystem> Systems,
        AppUser? MatchedAuthorUser,
        string FormattedTitle,
        string ReferenceLinkLabel,
        string RoutingSource,
        ChangeStatus TargetStatus);
}

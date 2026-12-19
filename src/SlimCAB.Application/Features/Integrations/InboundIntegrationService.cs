using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Admin;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;

namespace SlimCAB.Application.Features.Integrations;

public sealed record InboundApiKeyDto(
    Guid Id,
    string Name,
    string KeyPrefix,
    IntegrationImportMode DefaultImportMode,
    ChangeCategory DefaultCategory,
    Guid? DefaultTeamId,
    string DefaultTeamName,
    Guid? DefaultManagedSystemId,
    string DefaultManagedSystemCode,
    DateTime? ExpiresAtUtc,
    bool IsActive,
    DateTime? LastUsedAtUtc,
    int TotalIngestedCount,
    DateTime CreatedAtUtc);

public sealed record CreateInboundApiKeyRequest(
    string Name,
    IntegrationImportMode DefaultImportMode,
    ChangeCategory DefaultCategory,
    Guid? DefaultTeamId,
    Guid? DefaultManagedSystemId,
    DateTime? ExpiresAtUtc);

public sealed record CreateInboundApiKeyResult(
    bool Success,
    Guid? KeyId,
    string? OneTimePlaintextKey,
    string? KeyPrefix,
    string? Error);

public sealed record InboundChangeIngestRequest(
    string Title,
    string? ExternalId = null,
    string? DisplayKey = null,
    string? Summary = null,
    string? ReferenceUrl = null,
    string? ReferenceLabel = null,
    string? ExternalStatus = null,
    string? AuthorEmail = null,
    string? AuthorUsername = null,
    string? TeamCode = null,
    IReadOnlyList<string>? SystemCodes = null,
    ChangeCategory? Category = null,
    IntegrationImportMode? ImportMode = null,
    DateTime? PlannedStartUtc = null,
    DateTime? PlannedEndUtc = null);

public sealed record InboundChangeIngestResult(
    bool IsAuthenticated,
    bool IsValid,
    bool WasCreated,
    Guid? ChangeId,
    ChangeStatus? Status,
    string? ResolvedTeam,
    IReadOnlyList<string> ResolvedSystems,
    string? RoutingSource,
    string? Error);

/// <summary>
/// Manages SHA-256-hashed inbound API keys and processes idempotent push change ingestion from CI/CD pipelines and external tools.
/// </summary>
public sealed class InboundIntegrationService
{
    public const string KeyTokenPrefix = "scab_";
    private const int StoredPrefixLength = 13;
    private const string RandomAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";

    private readonly IAppDbContextFactory _dbFactory;
    private readonly ExternalMarkerMatcher _markerMatcher;
    private readonly UrlPatternMatcher _urlMatcher;
    private readonly ChangeStateMachine _stateMachine;
    private readonly IAuditWriter _auditWriter;
    private readonly IDateTimeProvider _clock;

    public InboundIntegrationService(
        IAppDbContextFactory dbFactory,
        ExternalMarkerMatcher markerMatcher,
        UrlPatternMatcher urlMatcher,
        ChangeStateMachine stateMachine,
        IAuditWriter auditWriter,
        IDateTimeProvider clock)
    {
        _dbFactory = dbFactory;
        _markerMatcher = markerMatcher;
        _urlMatcher = urlMatcher;
        _stateMachine = stateMachine;
        _auditWriter = auditWriter;
        _clock = clock;
    }

    public async Task<IReadOnlyList<InboundApiKeyDto>> GetKeysAsync(
        bool includeRevoked = true,
        CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var query = db.InboundApiKeys.AsNoTracking()
            .Include(k => k.DefaultTeam)
            .Include(k => k.DefaultManagedSystem)
            .AsQueryable();

        if (!includeRevoked)
        {
            query = query.Where(k => k.IsActive);
        }

        var keys = await query
            .OrderByDescending(k => k.IsActive)
            .ThenByDescending(k => k.CreatedAtUtc)
            .ToListAsync(ct);

        return keys.Select(k => new InboundApiKeyDto(
            k.Id,
            k.Name,
            k.KeyPrefix,
            k.DefaultImportMode,
            k.DefaultCategory,
            k.DefaultTeamId,
            k.DefaultTeam?.Name ?? string.Empty,
            k.DefaultManagedSystemId,
            k.DefaultManagedSystem?.Code ?? string.Empty,
            k.ExpiresAtUtc,
            k.IsActive,
            k.LastUsedAtUtc,
            k.TotalIngestedCount,
            k.CreatedAtUtc)).ToList();
    }

    public async Task<CreateInboundApiKeyResult> CreateKeyAsync(
        CreateInboundApiKeyRequest request,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.Admin)
        {
            return new CreateInboundApiKeyResult(false, null, null, null, "Only administrators can create inbound API keys.");
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return new CreateInboundApiKeyResult(false, null, null, null, "Key name is required.");
        }

        var now = _clock.UtcNow;
        DateTime? expiresUtc = request.ExpiresAtUtc.HasValue
            ? DateTime.SpecifyKind(request.ExpiresAtUtc.Value, DateTimeKind.Utc)
            : null;

        if (expiresUtc.HasValue && expiresUtc.Value <= now)
        {
            return new CreateInboundApiKeyResult(false, null, null, null, "Expiration date must be in the future.");
        }

        var plaintextKey = GenerateRandomKey();
        var prefix = plaintextKey[..StoredPrefixLength];
        var hashHex = ComputeSha256Hex(plaintextKey);

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = new InboundApiKey
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            KeyPrefix = prefix,
            KeyHashSha256 = hashHex,
            DefaultImportMode = request.DefaultImportMode,
            DefaultCategory = request.DefaultCategory,
            DefaultTeamId = request.DefaultTeamId,
            DefaultManagedSystemId = request.DefaultManagedSystemId,
            ExpiresAtUtc = expiresUtc,
            IsActive = true,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = now
        };

        db.InboundApiKeys.Add(entity);
        _auditWriter.Record(
            db,
            AuditEventType.IntegrationUpdated,
            nameof(InboundApiKey),
            entity.Id,
            actor,
            $"Created inbound API key '{entity.Name}' ({entity.KeyPrefix}...)",
            details: new
            {
                entity.Name,
                entity.KeyPrefix,
                ImportMode = entity.DefaultImportMode.ToString(),
                Category = entity.DefaultCategory.ToString(),
                entity.ExpiresAtUtc
            });

        await db.SaveChangesAsync(ct);
        return new CreateInboundApiKeyResult(true, entity.Id, plaintextKey, prefix, null);
    }

    public async Task<(bool Success, string? Error)> RevokeKeyAsync(
        Guid keyId,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.Admin)
        {
            return (false, "Only administrators can revoke inbound API keys.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.InboundApiKeys.FirstOrDefaultAsync(k => k.Id == keyId, ct);
        if (entity is null)
        {
            return (false, "Inbound API key not found.");
        }

        if (!entity.IsActive)
        {
            return (true, null);
        }

        entity.IsActive = false;
        _auditWriter.Record(
            db,
            AuditEventType.IntegrationUpdated,
            nameof(InboundApiKey),
            entity.Id,
            actor,
            $"Revoked inbound API key '{entity.Name}' ({entity.KeyPrefix}...)");

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task<bool> IsValidApiKeyAsync(string rawApiKey, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var key = await AuthenticateKeyAsync(db, rawApiKey, _clock.UtcNow, ct);
        return key is not null;
    }

    public async Task<InboundChangeIngestResult> IngestAsync(
        string? rawApiKey,
        InboundChangeIngestRequest? request,
        CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        var apiKey = await AuthenticateKeyAsync(db, rawApiKey, now, ct);
        if (apiKey is null)
        {
            return new InboundChangeIngestResult(
                IsAuthenticated: false,
                IsValid: false,
                WasCreated: false,
                ChangeId: null,
                Status: null,
                ResolvedTeam: null,
                ResolvedSystems: [],
                RoutingSource: null,
                Error: "Invalid, expired, or revoked API key.");
        }

        if (request is null || string.IsNullOrWhiteSpace(request.Title))
        {
            return new InboundChangeIngestResult(
                IsAuthenticated: true,
                IsValid: false,
                WasCreated: false,
                ChangeId: null,
                Status: null,
                ResolvedTeam: null,
                ResolvedSystems: [],
                RoutingSource: null,
                Error: "Field 'title' is required.");
        }

        if (request.PlannedStartUtc.HasValue != request.PlannedEndUtc.HasValue)
        {
            return new InboundChangeIngestResult(
                IsAuthenticated: true,
                IsValid: false,
                WasCreated: false,
                ChangeId: null,
                Status: null,
                ResolvedTeam: null,
                ResolvedSystems: [],
                RoutingSource: null,
                Error: "Provide both 'plannedStartUtc' and 'plannedEndUtc' when specifying a planned window.");
        }

        if (request.PlannedStartUtc.HasValue && request.PlannedEndUtc.HasValue
            && request.PlannedEndUtc.Value <= request.PlannedStartUtc.Value)
        {
            return new InboundChangeIngestResult(
                IsAuthenticated: true,
                IsValid: false,
                WasCreated: false,
                ChangeId: null,
                Status: null,
                ResolvedTeam: null,
                ResolvedSystems: [],
                RoutingSource: null,
                Error: "'plannedEndUtc' must be after 'plannedStartUtc'.");
        }

        if (!string.IsNullOrWhiteSpace(request.ReferenceUrl) && !UrlSafetyValidator.IsSafeHttpUrl(request.ReferenceUrl))
        {
            return new InboundChangeIngestResult(
                IsAuthenticated: true,
                IsValid: false,
                WasCreated: false,
                ChangeId: null,
                Status: null,
                ResolvedTeam: null,
                ResolvedSystems: [],
                RoutingSource: null,
                Error: "Field 'referenceUrl' must be an absolute http:// or https:// URL.");
        }

        var cleanExternalId = string.IsNullOrWhiteSpace(request.ExternalId)
            ? null
            : Truncate(request.ExternalId.Trim(), 200);
        var cleanExternalStatus = Truncate(request.ExternalStatus?.Trim(), 80);
        var cleanDisplayKey = Truncate(request.DisplayKey?.Trim(), 80);
        var normalizedRefUrl = ExternalIntegrationSyncService.NormalizeUrl(request.ReferenceUrl);

        // 1. Idempotency check by (InboundApiKeyId, ExternalItemId)
        if (cleanExternalId is not null)
        {
            var existingByKey = await db.ChangeRequests
                .Include(c => c.SubmittingTeam)
                .Include(c => c.AffectedSystems).ThenInclude(s => s.ManagedSystem)
                .FirstOrDefaultAsync(c => c.InboundApiKeyId == apiKey.Id && c.ExternalItemId == cleanExternalId, ct);

            if (existingByKey is not null)
            {
                if (cleanExternalStatus.Length > 0 && !string.Equals(existingByKey.ExternalStatus, cleanExternalStatus, StringComparison.Ordinal))
                {
                    existingByKey.ExternalStatus = cleanExternalStatus;
                }

                apiKey.LastUsedAtUtc = now;
                await db.SaveChangesAsync(ct);

                return new InboundChangeIngestResult(
                    IsAuthenticated: true,
                    IsValid: true,
                    WasCreated: false,
                    ChangeId: existingByKey.Id,
                    Status: existingByKey.Status,
                    ResolvedTeam: existingByKey.SubmittingTeam?.Name ?? "Unassigned",
                    ResolvedSystems: existingByKey.AffectedSystems.Where(s => s.ManagedSystem is not null).Select(s => s.ManagedSystem!.Code).ToList(),
                    RoutingSource: "Existing externalId match",
                    Error: null);
            }
        }

        // 2. Idempotency check against existing manual/imported ReferenceLink URL
        if (normalizedRefUrl.Length > 0)
        {
            var rawTrimmedLower = (request.ReferenceUrl ?? string.Empty).Trim().ToLowerInvariant();
            var normLower = normalizedRefUrl.ToLowerInvariant();
            var normWithSlashLower = normLower.EndsWith('/') ? normLower : normLower + "/";
            var candidateVariants = new[] { rawTrimmedLower, normLower, normWithSlashLower }
                .Where(v => v.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var candidateLinks = await db.ChangeReferenceLinks.AsNoTracking()
                .Where(l => candidateVariants.Contains(l.Url.ToLower()))
                .Select(l => new { l.ChangeRequestId, l.Url })
                .ToListAsync(ct);

            var matchedLink = candidateLinks.FirstOrDefault(l =>
                string.Equals(ExternalIntegrationSyncService.NormalizeUrl(l.Url), normalizedRefUrl, StringComparison.OrdinalIgnoreCase));

            if (matchedLink is not null)
            {
                var existingByUrl = await db.ChangeRequests
                    .Include(c => c.SubmittingTeam)
                    .Include(c => c.AffectedSystems).ThenInclude(s => s.ManagedSystem)
                    .FirstOrDefaultAsync(c => c.Id == matchedLink.ChangeRequestId, ct);

                if (existingByUrl is not null)
                {
                    if (!existingByUrl.InboundApiKeyId.HasValue && !existingByUrl.ExternalIntegrationId.HasValue && cleanExternalId is not null)
                    {
                        existingByUrl.InboundApiKeyId = apiKey.Id;
                        existingByUrl.ExternalItemId = cleanExternalId;
                        existingByUrl.ExternalDisplayKey = cleanDisplayKey;
                    }

                    if (cleanExternalStatus.Length > 0 && !string.Equals(existingByUrl.ExternalStatus, cleanExternalStatus, StringComparison.Ordinal))
                    {
                        existingByUrl.ExternalStatus = cleanExternalStatus;
                    }

                    apiKey.LastUsedAtUtc = now;
                    await db.SaveChangesAsync(ct);

                    return new InboundChangeIngestResult(
                        IsAuthenticated: true,
                        IsValid: true,
                        WasCreated: false,
                        ChangeId: existingByUrl.Id,
                        Status: existingByUrl.Status,
                        ResolvedTeam: existingByUrl.SubmittingTeam?.Name ?? "Unassigned",
                        ResolvedSystems: existingByUrl.AffectedSystems.Where(s => s.ManagedSystem is not null).Select(s => s.ManagedSystem!.Code).ToList(),
                        RoutingSource: "Existing referenceUrl match",
                        Error: null);
                }
            }
        }

        // 3. Resolve routing cascade
        var teams = await db.Teams.AsNoTracking().Where(t => t.IsActive).ToListAsync(ct);
        var systems = await db.ManagedSystems.AsNoTracking().Where(s => s.IsActive).ToListAsync(ct);
        var urlRules = await db.UrlMatchRules.AsNoTracking().Where(r => r.IsActive).ToListAsync(ct);
        var users = await db.AppUsers.AsNoTracking()
            .Where(u => u.IsActive && u.Username != UserAdminService.SystemIntegrationUsername)
            .ToListAsync(ct);

        var teamsById = teams.ToDictionary(t => t.Id);
        var teamsByCode = teams.GroupBy(t => t.ShortCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var systemsById = systems.ToDictionary(s => s.Id);
        var systemsByCode = systems.GroupBy(s => s.Code, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        Guid? resolvedTeamId = null;
        var resolvedSystems = new List<ManagedSystem>();
        var routingReasons = new List<string>();

        // Evaluate optional [CAB:CODE] tag in title so title markers get stripped cleanly even on inbound payloads
        var markerEval = _markerMatcher.Evaluate([], request.Title, request.Summary, "", "[CAB]", "");
        var cleanTitleBase = markerEval.IsMatch ? markerEval.CleanedTitle : request.Title.Trim();

        // Tier 1: Explicit payload teamCode / systemCodes or [CAB:CODE] hint
        var explicitCodes = new List<string>();
        if (request.SystemCodes is not null)
        {
            explicitCodes.AddRange(request.SystemCodes.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()));
        }

        explicitCodes.AddRange(markerEval.ExtractedCodeHints);

        var matchedPayloadCodes = new List<string>();
        foreach (var code in explicitCodes)
        {
            if (systemsByCode.TryGetValue(code, out var sys) && resolvedSystems.All(s => s.Id != sys.Id))
            {
                resolvedSystems.Add(sys);
                matchedPayloadCodes.Add(sys.Code);
            }
        }

        if (!string.IsNullOrWhiteSpace(request.TeamCode) && teamsByCode.TryGetValue(request.TeamCode.Trim(), out var payloadTeam))
        {
            if (apiKey.DefaultTeamId.HasValue && apiKey.DefaultTeamId.Value != payloadTeam.Id)
            {
                return new InboundChangeIngestResult(
                    IsAuthenticated: true,
                    IsValid: false,
                    WasCreated: false,
                    ChangeId: null,
                    Status: null,
                    ResolvedTeam: null,
                    ResolvedSystems: [],
                    RoutingSource: null,
                    Error: "API key is scoped to its assigned team and cannot submit changes for another team.");
            }

            resolvedTeamId = payloadTeam.Id;
            matchedPayloadCodes.Add(payloadTeam.ShortCode);
        }
        else
        {
            foreach (var code in markerEval.ExtractedCodeHints)
            {
                if (!resolvedTeamId.HasValue && teamsByCode.TryGetValue(code, out var hintedTeam))
                {
                    resolvedTeamId = hintedTeam.Id;
                    matchedPayloadCodes.Add(hintedTeam.ShortCode);
                }
            }
        }

        if (!resolvedTeamId.HasValue && resolvedSystems.Count > 0 && teamsById.ContainsKey(resolvedSystems[0].OwnerTeamId))
        {
            resolvedTeamId = resolvedSystems[0].OwnerTeamId;
        }

        if (matchedPayloadCodes.Count > 0)
        {
            routingReasons.Add($"Payload Code ({string.Join(", ", matchedPayloadCodes.Distinct(StringComparer.OrdinalIgnoreCase))})");
        }

        // Tier 2: Author Email / Username SSO match (also preserves Four-Eyes CreatedByUserId)
        AppUser? matchedAuthor = null;
        if (!string.IsNullOrWhiteSpace(request.AuthorEmail))
        {
            var email = request.AuthorEmail.Trim();
            matchedAuthor = users.FirstOrDefault(u => !string.IsNullOrWhiteSpace(u.Email) && string.Equals(u.Email.Trim(), email, StringComparison.OrdinalIgnoreCase));
        }

        if (matchedAuthor is null && !string.IsNullOrWhiteSpace(request.AuthorUsername))
        {
            var uname = request.AuthorUsername.Trim();
            matchedAuthor = users.FirstOrDefault(u => string.Equals(u.Username, uname, StringComparison.OrdinalIgnoreCase));
        }

        if (!resolvedTeamId.HasValue && matchedAuthor?.TeamId is { } authorTeamId && teamsById.ContainsKey(authorTeamId))
        {
            resolvedTeamId = authorTeamId;
            routingReasons.Add($"Author Match ({(!string.IsNullOrWhiteSpace(matchedAuthor.Email) ? matchedAuthor.Email : matchedAuthor.Username)})");
        }

        // Tier 3: URL Match Rules & API Key Defaults
        var urlMatch = !string.IsNullOrWhiteSpace(request.ReferenceUrl)
            ? _urlMatcher.Match(request.ReferenceUrl, urlRules)
            : null;

        if (resolvedSystems.Count == 0 && urlMatch is not null && systemsById.TryGetValue(urlMatch.ManagedSystemId, out var ruleSys))
        {
            resolvedSystems.Add(ruleSys);
            if (!resolvedTeamId.HasValue && teamsById.ContainsKey(ruleSys.OwnerTeamId))
            {
                resolvedTeamId = ruleSys.OwnerTeamId;
            }

            routingReasons.Add($"URL Match Rule ({ruleSys.Code})");
        }

        if (resolvedSystems.Count == 0 && apiKey.DefaultManagedSystemId.HasValue && systemsById.TryGetValue(apiKey.DefaultManagedSystemId.Value, out var defSys))
        {
            resolvedSystems.Add(defSys);
            if (!resolvedTeamId.HasValue && teamsById.ContainsKey(defSys.OwnerTeamId))
            {
                resolvedTeamId = defSys.OwnerTeamId;
            }

            routingReasons.Add($"API Key Default ({defSys.Code})");
        }

        if (apiKey.DefaultTeamId.HasValue && teamsById.TryGetValue(apiKey.DefaultTeamId.Value, out var scopedTeam))
        {
            if (!resolvedTeamId.HasValue)
            {
                resolvedTeamId = scopedTeam.Id;
                routingReasons.Add($"API Key Default ({scopedTeam.ShortCode})");
            }
            else if (resolvedTeamId.Value != scopedTeam.Id)
            {
                resolvedTeamId = scopedTeam.Id;
                routingReasons.Add($"API Key Scope ({scopedTeam.ShortCode})");
            }
        }

        var routingSource = routingReasons.Count > 0
            ? string.Join(" + ", routingReasons)
            : "Unassigned (Needs Team Claim)";

        var formattedTitle = ExternalMarkerMatcher.FormatImportedTitle(cleanDisplayKey, cleanTitleBase);
        var effectiveSummary = ExternalMarkerMatcher.NormalizeDescription(
            request.Summary,
            !string.IsNullOrEmpty(cleanDisplayKey) ? cleanDisplayKey : apiKey.Name);

        var effectiveCategory = request.Category ?? apiKey.DefaultCategory;
        var effectiveImportMode = request.ImportMode
            ?? (request.PlannedStartUtc.HasValue ? IntegrationImportMode.ScheduledTbd : apiKey.DefaultImportMode);

        DateTime? plannedStartUtc = request.PlannedStartUtc.HasValue
            ? DateTime.SpecifyKind(request.PlannedStartUtc.Value, DateTimeKind.Utc)
            : null;
        DateTime? plannedEndUtc = request.PlannedEndUtc.HasValue
            ? DateTime.SpecifyKind(request.PlannedEndUtc.Value, DateTimeKind.Utc)
            : null;

        var targetStatus = ChangeStatus.Draft;
        if (effectiveImportMode == IntegrationImportMode.ScheduledTbd && resolvedTeamId.HasValue && resolvedSystems.Count > 0)
        {
            var hasHardFreeze = false;
            if (plannedStartUtc.HasValue && plannedEndUtc.HasValue)
            {
                var sysIds = resolvedSystems.Select(s => s.Id).ToHashSet();
                var activeHardFreezes = await db.FreezeWindows.AsNoTracking()
                    .Include(f => f.TargetSystems)
                    .Where(f => f.IsActive
                        && f.Severity == FreezeSeverity.HardFreeze
                        && f.StartUtc < plannedEndUtc.Value
                        && f.EndUtc > plannedStartUtc.Value)
                    .ToListAsync(ct);

                hasHardFreeze = activeHardFreezes.Any(f =>
                    f.AppliesToAllSystems || f.TargetSystems.Any(ts => sysIds.Contains(ts.ManagedSystemId)));
            }

            var highestCrit = resolvedSystems.Max(s => s.Criticality);
            var validation = _stateMachine.Validate(
                new ChangeValidationInput(
                    formattedTitle,
                    effectiveSummary,
                    resolvedSystems.Select(s => s.Id).ToList(),
                    effectiveCategory,
                    IsDraft: false,
                    PlannedStartUtc: plannedStartUtc,
                    PlannedEndUtc: plannedEndUtc,
                    ImpactLevel: ImpactLevel.None,
                    DowntimeMinutes: 0,
                    RiskLevel: RiskLevel.Low,
                    RollbackCapability: RollbackCapability.AutomatedOrSimple,
                    RollbackNotes: string.Empty,
                    FreezeExceptionReason: string.Empty),
                highestCrit,
                hasHardFreezeConflict: hasHardFreeze,
                dateOptional: true);

            if (validation.IsValid)
            {
                targetStatus = ChangeStatus.Scheduled;
            }
            else
            {
                routingSource += hasHardFreeze
                    ? " [Fallback to Draft: Active Hard Freeze conflict]"
                    : " [Fallback to Draft: Extended CAB details required]";
            }
        }

        var systemUser = await ExternalIntegrationSyncService.EnsureSystemIntegrationUserAsync(db, now, ct);
        var createdByUserId = matchedAuthor?.Id ?? systemUser.Id;

        var change = new ChangeRequest
        {
            Id = Guid.NewGuid(),
            Title = formattedTitle,
            Summary = effectiveSummary,
            SubmittingTeamId = resolvedTeamId,
            Category = effectiveCategory,
            Status = targetStatus,
            PlannedStartUtc = plannedStartUtc,
            PlannedEndUtc = plannedEndUtc,
            ImpactLevel = ImpactLevel.None,
            DowntimeMinutes = 0,
            RiskLevel = RiskLevel.Low,
            TestStatus = TestStatus.TestedOnStaging,
            RollbackCapability = RollbackCapability.AutomatedOrSimple,
            NeedsPostReview = effectiveCategory == ChangeCategory.Emergency,
            InboundApiKeyId = apiKey.Id,
            ExternalItemId = cleanExternalId,
            ExternalDisplayKey = cleanDisplayKey,
            ExternalStatus = cleanExternalStatus,
            CreatedByUserId = createdByUserId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        foreach (var sys in resolvedSystems)
        {
            change.AffectedSystems.Add(new ChangeAffectedSystem
            {
                ChangeRequestId = change.Id,
                ManagedSystemId = sys.Id
            });
        }

        if (!string.IsNullOrWhiteSpace(request.ReferenceUrl))
        {
            var cleanUrl = request.ReferenceUrl.Trim();
            var label = !string.IsNullOrWhiteSpace(request.ReferenceLabel)
                ? request.ReferenceLabel.Trim()
                : (urlMatch is not null && !string.IsNullOrWhiteSpace(urlMatch.SuggestedLabel)
                    ? urlMatch.SuggestedLabel
                    : (!string.IsNullOrEmpty(cleanDisplayKey) ? cleanDisplayKey : UrlPatternMatcher.BuildFallbackLabel(cleanUrl)));

            change.ReferenceLinks.Add(new ChangeReferenceLink
            {
                Id = Guid.NewGuid(),
                ChangeRequestId = change.Id,
                Url = Truncate(cleanUrl, 1000),
                Label = Truncate(label, 200)
            });
        }

        db.ChangeRequests.Add(change);

        apiKey.LastUsedAtUtc = now;
        apiKey.TotalIngestedCount++;

        var resolvedTeamName = resolvedTeamId.HasValue && teamsById.TryGetValue(resolvedTeamId.Value, out var tEntity)
            ? tEntity.Name
            : "Unassigned";
        var resolvedSystemCodes = resolvedSystems.Select(s => s.Code).ToList();

        var auditActor = new CurrentUserInfo(
            systemUser.Id,
            systemUser.Username,
            $"Inbound API ({apiKey.Name})",
            string.Empty,
            UserRole.Admin,
            null,
            string.Empty);

        _auditWriter.Record(
            db,
            AuditEventType.ExternalChangeImported,
            nameof(ChangeRequest),
            change.Id,
            auditActor,
            $"Ingested change via inbound API key '{apiKey.Name}' ({apiKey.KeyPrefix}...) as {change.Status} (Team: {resolvedTeamName}, Systems: {(resolvedSystemCodes.Count > 0 ? string.Join(", ", resolvedSystemCodes) : "Unassigned")})",
            changeRequestId: change.Id,
            details: new
            {
                ApiKeyId = apiKey.Id,
                ApiKeyName = apiKey.Name,
                ApiKeyPrefix = apiKey.KeyPrefix,
                ExternalId = cleanExternalId,
                DisplayKey = cleanDisplayKey,
                ReferenceUrl = request.ReferenceUrl,
                routingSource
            });

        await db.SaveChangesAsync(ct);

        return new InboundChangeIngestResult(
            IsAuthenticated: true,
            IsValid: true,
            WasCreated: true,
            ChangeId: change.Id,
            Status: change.Status,
            ResolvedTeam: resolvedTeamName,
            ResolvedSystems: resolvedSystemCodes,
            RoutingSource: routingSource,
            Error: null);
    }

    private static async Task<InboundApiKey?> AuthenticateKeyAsync(
        IAppDbContext db,
        string? rawApiKey,
        DateTime nowUtc,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rawApiKey))
        {
            return null;
        }

        var trimmed = rawApiKey.Trim();
        if (!trimmed.StartsWith(KeyTokenPrefix, StringComparison.Ordinal) || trimmed.Length < StoredPrefixLength + 8)
        {
            return null;
        }

        var prefix = trimmed[..StoredPrefixLength];
        var candidateHashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(trimmed));

        var candidates = await db.InboundApiKeys
            .Where(k => k.IsActive && k.KeyPrefix == prefix)
            .ToListAsync(ct);

        foreach (var candidate in candidates)
        {
            if (candidate.ExpiresAtUtc.HasValue && candidate.ExpiresAtUtc.Value <= nowUtc)
            {
                continue;
            }

            byte[] storedBytes;
            try
            {
                storedBytes = Convert.FromHexString(candidate.KeyHashSha256);
            }
            catch (FormatException)
            {
                continue;
            }

            if (CryptographicOperations.FixedTimeEquals(candidateHashBytes, storedBytes))
            {
                return candidate;
            }
        }

        return null;
    }

    private static string GenerateRandomKey()
    {
        var chars = new char[40];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = RandomAlphabet[RandomNumberGenerator.GetInt32(RandomAlphabet.Length)];
        }

        return KeyTokenPrefix + new string(chars);
    }

    public static string ComputeSha256Hex(string input)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));

    private static string Truncate(string? value, int maxLen)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        return value.Length <= maxLen ? value : value[..maxLen];
    }
}

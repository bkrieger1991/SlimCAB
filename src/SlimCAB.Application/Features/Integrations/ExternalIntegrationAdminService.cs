using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;

namespace SlimCAB.Application.Features.Integrations;

/// <summary>
/// Manages external change source connection records, encrypted credential rotation, and audit logging.
/// </summary>
public sealed class ExternalIntegrationAdminService
{
    private readonly IAppDbContextFactory _dbFactory;
    private readonly ITokenProtector _tokenProtector;
    private readonly IExternalUrlValidator _urlValidator;
    private readonly IAuditWriter _auditWriter;
    private readonly IDateTimeProvider _clock;

    public ExternalIntegrationAdminService(
        IAppDbContextFactory dbFactory,
        ITokenProtector tokenProtector,
        IExternalUrlValidator urlValidator,
        IAuditWriter auditWriter,
        IDateTimeProvider clock)
    {
        _dbFactory = dbFactory;
        _tokenProtector = tokenProtector;
        _urlValidator = urlValidator;
        _auditWriter = auditWriter;
        _clock = clock;
    }

    public async Task<IReadOnlyList<ExternalIntegrationDto>> GetIntegrationsAsync(
        bool includeInactive = false,
        CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var query = db.ExternalIntegrations.AsNoTracking()
            .Include(x => x.DefaultTeam)
            .Include(x => x.DefaultManagedSystem)
            .AsQueryable();

        if (!includeInactive)
        {
            query = query.Where(x => x.IsActive);
        }

        var items = await query
            .OrderByDescending(x => x.IsActive)
            .ThenBy(x => x.Name)
            .ToListAsync(ct);

        return items.Select(MapDto).ToList();
    }

    public async Task<bool> HasActiveIntegrationsAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.ExternalIntegrations.AsNoTracking().AnyAsync(x => x.IsActive, ct);
    }

    public async Task<(bool Success, Guid? IntegrationId, string? Error)> UpsertAsync(
        UpsertExternalIntegrationRequest request,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.Admin)
        {
            return (false, null, "Only administrators can manage external integrations.");
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return (false, null, "Connection name is required.");
        }

        var (urlValid, urlError) = _urlValidator.ValidateBaseUrl(request.BaseUrl);
        if (!urlValid)
        {
            return (false, null, urlError);
        }

        var hasAnyMarker = ExternalMarkerMatcher.ParseMarkerCsv(request.LabelMarkersCsv).Count > 0
            || ExternalMarkerMatcher.ParseMarkerCsv(request.TitleMarkersCsv).Count > 0
            || ExternalMarkerMatcher.ParseMarkerCsv(request.BodyMarkersCsv).Count > 0;

        if (!hasAnyMarker)
        {
            return (false, null, "Configure at least one label, title, or body marker to prevent unfiltered imports.");
        }

        if (request.LookbackDays is < 1 or > 365)
        {
            return (false, null, "Lookback window must be between 1 and 365 days.");
        }

        if (request.PollingIntervalMinutes is < 0 or > 1440)
        {
            return (false, null, "Polling interval must be 0 (manual only) or between 1 and 1440 minutes.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var now = _clock.UtcNow;
        var isNew = !request.Id.HasValue;
        ExternalIntegration entity;
        var tokenRotated = false;

        if (isNew)
        {
            if (string.IsNullOrWhiteSpace(request.NewPlaintextToken))
            {
                return (false, null, "An API token is required when creating a new integration.");
            }

            var rawToken = request.NewPlaintextToken.Trim();
            entity = new ExternalIntegration
            {
                Id = Guid.NewGuid(),
                EncryptedToken = _tokenProtector.Protect(rawToken),
                MaskedTokenHint = _tokenProtector.BuildMaskedHint(rawToken),
                CreatedAtUtc = now
            };
            tokenRotated = true;
            db.ExternalIntegrations.Add(entity);
        }
        else
        {
            var existing = await db.ExternalIntegrations.FirstOrDefaultAsync(x => x.Id == request.Id!.Value, ct);
            if (existing is null)
            {
                return (false, null, "Integration connection not found.");
            }

            entity = existing;
            if (!string.IsNullOrWhiteSpace(request.NewPlaintextToken))
            {
                var rawToken = request.NewPlaintextToken.Trim();
                entity.EncryptedToken = _tokenProtector.Protect(rawToken);
                entity.MaskedTokenHint = _tokenProtector.BuildMaskedHint(rawToken);
                entity.IsAutoPaused = false;
                entity.ConsecutiveAuthFailures = 0;
                tokenRotated = true;
            }
        }

        entity.Name = request.Name.Trim();
        entity.ProviderType = request.ProviderType;
        entity.BaseUrl = request.BaseUrl.Trim().TrimEnd('/');
        entity.AuthMode = request.AuthMode;
        entity.AuthUsername = (request.AuthUsername ?? string.Empty).Trim();
        entity.ScopeFilter = (request.ScopeFilter ?? string.Empty).Trim();
        entity.LabelMarkersCsv = (request.LabelMarkersCsv ?? string.Empty).Trim();
        entity.TitleMarkersCsv = (request.TitleMarkersCsv ?? string.Empty).Trim();
        entity.BodyMarkersCsv = (request.BodyMarkersCsv ?? string.Empty).Trim();
        entity.LookbackDays = request.LookbackDays;
        entity.IncludeDraftPullRequests = request.IncludeDraftPullRequests;
        entity.ImportMode = request.ImportMode;
        entity.DefaultCategory = request.DefaultCategory;
        entity.DefaultTeamId = request.DefaultTeamId;
        entity.DefaultManagedSystemId = request.DefaultManagedSystemId;
        entity.PollingIntervalMinutes = request.PollingIntervalMinutes;
        entity.IsActive = request.IsActive;
        entity.UpdatedAtUtc = now;

        var actionText = isNew
            ? $"Created {entity.ProviderType} integration '{entity.Name}'"
            : tokenRotated
                ? $"Updated {entity.ProviderType} integration '{entity.Name}' (API token rotated)"
                : $"Updated {entity.ProviderType} integration '{entity.Name}'";

        _auditWriter.Record(
            db,
            AuditEventType.IntegrationUpdated,
            nameof(ExternalIntegration),
            entity.Id,
            actor,
            actionText,
            details: new
            {
                Provider = entity.ProviderType.ToString(),
                entity.BaseUrl,
                entity.ScopeFilter,
                ImportMode = entity.ImportMode.ToString(),
                entity.PollingIntervalMinutes,
                entity.IsActive,
                TokenRotated = tokenRotated
            });

        await db.SaveChangesAsync(ct);
        return (true, entity.Id, null);
    }

    public async Task<(bool Success, string? Error)> ResumeAutoPausedAsync(
        Guid integrationId,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.Admin)
        {
            return (false, "Only administrators can resume paused integrations.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.ExternalIntegrations.FirstOrDefaultAsync(x => x.Id == integrationId, ct);
        if (entity is null)
        {
            return (false, "Integration connection not found.");
        }

        entity.IsAutoPaused = false;
        entity.ConsecutiveAuthFailures = 0;
        entity.UpdatedAtUtc = _clock.UtcNow;

        _auditWriter.Record(
            db,
            AuditEventType.IntegrationUpdated,
            nameof(ExternalIntegration),
            entity.Id,
            actor,
            $"Resumed auto-paused {entity.ProviderType} integration '{entity.Name}'");

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task<(bool Success, string? Error)> ArchiveAsync(
        Guid integrationId,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.Admin)
        {
            return (false, "Only administrators can archive integrations.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.ExternalIntegrations.FirstOrDefaultAsync(x => x.Id == integrationId, ct);
        if (entity is null)
        {
            return (false, "Integration connection not found.");
        }

        entity.IsActive = false;
        entity.UpdatedAtUtc = _clock.UtcNow;

        _auditWriter.Record(
            db,
            AuditEventType.IntegrationUpdated,
            nameof(ExternalIntegration),
            entity.Id,
            actor,
            $"Archived {entity.ProviderType} integration '{entity.Name}'");

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    internal static ExternalIntegrationDto MapDto(ExternalIntegration x)
        => new(
            x.Id,
            x.Name,
            x.ProviderType,
            x.BaseUrl,
            x.AuthMode,
            x.AuthUsername,
            !string.IsNullOrEmpty(x.EncryptedToken),
            x.MaskedTokenHint,
            x.ScopeFilter,
            x.LabelMarkersCsv,
            x.TitleMarkersCsv,
            x.BodyMarkersCsv,
            x.LookbackDays,
            x.IncludeDraftPullRequests,
            x.ImportMode,
            x.DefaultCategory,
            x.DefaultTeamId,
            x.DefaultTeam?.Name ?? string.Empty,
            x.DefaultManagedSystemId,
            x.DefaultManagedSystem?.Code ?? string.Empty,
            x.PollingIntervalMinutes,
            x.IsActive,
            x.IsAutoPaused,
            x.ConsecutiveAuthFailures,
            x.LastSyncedAtUtc,
            x.LastSyncOutcome,
            x.LastSyncMessage,
            x.LastSyncImportedCount);
}

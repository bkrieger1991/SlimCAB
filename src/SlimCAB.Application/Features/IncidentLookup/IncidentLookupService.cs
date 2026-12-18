using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;

namespace SlimCAB.Application.Features.IncidentLookup;

public sealed record IncidentLookupQuery(
    DateTime FromUtc,
    DateTime ToUtc,
    Guid? SystemId = null,
    int HopDepth = 1,
    Guid? SiteId = null,
    ChangeStatus? Status = null,
    bool EmergencyOnly = false,
    string? SearchText = null);

public sealed record IncidentLookupItemDto(
    ChangeListItemDto Change,
    bool IsDirect,
    int Hops,
    string RelationshipLabel);

public sealed record IncidentLookupResult(
    IReadOnlyList<IncidentLookupItemDto> DirectChanges,
    IReadOnlyList<IncidentLookupItemDto> RelatedSystemChanges);

/// <summary>
/// Provides fast reverse lookup of recent changes across systems and their 1-2 hop dependencies.
/// </summary>
public sealed class IncidentLookupService
{
    private readonly IAppDbContextFactory _dbFactory;
    private readonly DependencyGraphResolver _graphResolver;
    private readonly IAuditWriter _auditWriter;
    private readonly IDateTimeProvider _clock;

    public IncidentLookupService(
        IAppDbContextFactory dbFactory,
        DependencyGraphResolver graphResolver,
        IAuditWriter auditWriter,
        IDateTimeProvider clock)
    {
        _dbFactory = dbFactory;
        _graphResolver = graphResolver;
        _auditWriter = auditWriter;
        _clock = clock;
    }

    public async Task<IncidentLookupResult> SearchAsync(
        IncidentLookupQuery query,
        CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        var fromUtc = DateTime.SpecifyKind(query.FromUtc, DateTimeKind.Utc);
        var toUtc = DateTime.SpecifyKind(query.ToUtc, DateTimeKind.Utc);

        var baseQuery = db.ChangeRequests.AsNoTracking()
            .Include(c => c.SubmittingTeam)
            .Include(c => c.CreatedByUser)
            .Include(c => c.ReferenceLinks)
            .Include(c => c.AffectedSystems).ThenInclude(s => s.ManagedSystem)
            .Include(c => c.AffectedSites).ThenInclude(s => s.Site)
            .Where(c => c.Status != ChangeStatus.Draft && c.Status != ChangeStatus.Canceled)
            .Where(c =>
                (c.ActualCompletedAtUtc.HasValue && c.ActualCompletedAtUtc.Value >= fromUtc && c.ActualCompletedAtUtc.Value <= toUtc)
                || (c.PlannedStartUtc.HasValue && c.PlannedEndUtc.HasValue && c.PlannedStartUtc.Value <= toUtc && c.PlannedEndUtc.Value >= fromUtc));

        if (query.SiteId.HasValue)
        {
            var siteId = query.SiteId.Value;
            baseQuery = baseQuery.Where(c => c.AffectedSites.Any(s => s.SiteId == siteId));
        }

        if (query.Status.HasValue)
        {
            baseQuery = baseQuery.Where(c => c.Status == query.Status.Value);
        }

        if (query.EmergencyOnly)
        {
            baseQuery = baseQuery.Where(c => c.Category == ChangeCategory.Emergency);
        }

        var candidates = await baseQuery
            .OrderByDescending(c => c.ActualCompletedAtUtc ?? c.PlannedStartUtc ?? c.CreatedAtUtc)
            .Take(300)
            .ToListAsync(ct);

        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            var term = query.SearchText.Trim();
            candidates = candidates.Where(c =>
                c.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || c.Summary.Contains(term, StringComparison.OrdinalIgnoreCase)
                || c.RollbackNotes.Contains(term, StringComparison.OrdinalIgnoreCase)
                || c.AffectedSystems.Any(s => s.ManagedSystem != null && (
                    s.ManagedSystem.Code.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || s.ManagedSystem.Name.Contains(term, StringComparison.OrdinalIgnoreCase)))
                || c.ReferenceLinks.Any(l => l.Url.Contains(term, StringComparison.OrdinalIgnoreCase) || l.Label.Contains(term, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        if (!query.SystemId.HasValue)
        {
            var allDirect = candidates
                .Select(c => new IncidentLookupItemDto(ChangeQueryService.MapListItem(c), true, 0, "Direct"))
                .ToList();
            return new IncidentLookupResult(allDirect, []);
        }

        var targetSystemId = query.SystemId.Value;
        var deps = await db.SystemDependencies.AsNoTracking().ToListAsync(ct);
        var codes = await db.ManagedSystems.AsNoTracking().ToDictionaryAsync(s => s.Id, s => s.Code, ct);
        var relatedNodes = _graphResolver.ResolveRelatedSystems(
            targetSystemId,
            deps,
            codes,
            Math.Clamp(query.HopDepth, 1, 2));
        var relatedMap = relatedNodes.ToDictionary(n => n.SystemId);

        var directList = new List<IncidentLookupItemDto>();
        var relatedList = new List<IncidentLookupItemDto>();

        foreach (var c in candidates)
        {
            var dto = ChangeQueryService.MapListItem(c);
            var isDirect = c.AffectedSystems.Any(s => s.ManagedSystemId == targetSystemId);

            if (isDirect)
            {
                directList.Add(new IncidentLookupItemDto(dto, true, 0, "Direct"));
                continue;
            }

            var matchedNode = c.AffectedSystems
                .Select(s => relatedMap.TryGetValue(s.ManagedSystemId, out var n) ? n : null)
                .FirstOrDefault(n => n is not null);

            if (matchedNode is not null)
            {
                var label = $"{matchedNode.Direction} ({matchedNode.Hops} hop): {matchedNode.PathDisplay}";
                relatedList.Add(new IncidentLookupItemDto(dto, false, matchedNode.Hops, label));
            }
        }

        return new IncidentLookupResult(directList, relatedList);
    }

    public async Task FlagAsIncidentCauseAsync(
        Guid changeId,
        string? incidentReferenceUrl,
        string? incidentNotes,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.TeamMember)
        {
            throw new UnauthorizedAccessException("TeamMember or higher role is required to flag incident causes.");
        }

        var cleanRefUrl = incidentReferenceUrl?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(cleanRefUrl) && !UrlSafetyValidator.IsSafeHttpUrl(cleanRefUrl))
        {
            throw new ArgumentException("Incident reference URL must use http:// or https://.", nameof(incidentReferenceUrl));
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var change = await db.ChangeRequests.FirstOrDefaultAsync(c => c.Id == changeId, ct);
        if (change is null) return;

        change.CausedIncident = true;
        change.NeedsPostReview = true;
        change.IncidentReferenceUrl = cleanRefUrl;
        change.IncidentNotes = incidentNotes?.Trim() ?? string.Empty;
        change.UpdatedAtUtc = _clock.UtcNow;

        _auditWriter.Record(
            db,
            AuditEventType.FlaggedAsIncidentCause,
            nameof(ChangeRequest),
            change.Id,
            actor,
            string.IsNullOrWhiteSpace(change.IncidentNotes)
                ? "Flagged as incident cause"
                : $"Flagged as incident cause: {change.IncidentNotes}",
            changeRequestId: change.Id,
            details: new { change.IncidentReferenceUrl, change.IncidentNotes });

        await db.SaveChangesAsync(ct);
    }
}

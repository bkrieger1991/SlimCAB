using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Common;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;

namespace SlimCAB.Application.Features.Changes;

/// <summary>
/// Queries change requests, pending team feedback, conflicts, and URL rule matches.
/// </summary>
public sealed class ChangeQueryService
{
    private readonly IAppDbContextFactory _dbFactory;
    private readonly ConflictDetector _conflictDetector;
    private readonly UrlPatternMatcher _urlMatcher;
    private readonly IDateTimeProvider _clock;

    public ChangeQueryService(
        IAppDbContextFactory dbFactory,
        ConflictDetector conflictDetector,
        UrlPatternMatcher urlMatcher,
        IDateTimeProvider clock)
    {
        _dbFactory = dbFactory;
        _conflictDetector = conflictDetector;
        _urlMatcher = urlMatcher;
        _clock = clock;
    }

    public async Task<IReadOnlyList<ChangeListItemDto>> GetChangesAsync(
        ChangeFilterQuery filter,
        CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        var query = db.ChangeRequests.AsNoTracking()
            .Include(c => c.SubmittingTeam)
            .Include(c => c.CreatedByUser)
            .Include(c => c.ReferenceLinks)
            .Include(c => c.AffectedSystems).ThenInclude(s => s.ManagedSystem)
            .Include(c => c.AffectedSites).ThenInclude(s => s.Site)
            .AsQueryable();

        if (filter.TeamId.HasValue)
        {
            query = query.Where(c => c.SubmittingTeamId == filter.TeamId.Value);
        }

        if (filter.SystemId.HasValue)
        {
            var sysId = filter.SystemId.Value;
            query = query.Where(c => c.AffectedSystems.Any(s => s.ManagedSystemId == sysId));
        }

        if (filter.SiteId.HasValue)
        {
            var siteId = filter.SiteId.Value;
            query = query.Where(c => c.AffectedSites.Any(s => s.SiteId == siteId));
        }

        if (filter.Category.HasValue)
        {
            query = query.Where(c => c.Category == filter.Category.Value);
        }

        if (filter.Status.HasValue)
        {
            query = query.Where(c => c.Status == filter.Status.Value);
        }
        else if (!filter.IncludeCompleted)
        {
            query = query.Where(c => c.Status != ChangeStatus.Completed
                && c.Status != ChangeStatus.RolledBack
                && c.Status != ChangeStatus.Canceled);
        }

        var items = await query
            .OrderBy(c => c.PlannedStartUtc ?? DateTime.MaxValue)
            .ThenByDescending(c => c.CreatedAtUtc)
            .Take(250)
            .ToListAsync(ct);

        if (!string.IsNullOrWhiteSpace(filter.SearchText))
        {
            var term = filter.SearchText.Trim();
            items = items.Where(c =>
                c.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || c.Summary.Contains(term, StringComparison.OrdinalIgnoreCase)
                || c.AffectedSystems.Any(s => s.ManagedSystem != null && (
                    s.ManagedSystem.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || s.ManagedSystem.Code.Contains(term, StringComparison.OrdinalIgnoreCase)))
                || c.ReferenceLinks.Any(l => l.Url.Contains(term, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        return items.Select(MapListItem).ToList();
    }

    public async Task<IReadOnlyList<ChangeListItemDto>> GetFeedChangesAsync(
        Guid? teamId,
        Guid? systemId,
        Guid? siteId,
        bool downtimeOnly,
        CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        var windowStart = now.AddDays(-30);
        var windowEnd = now.AddDays(365);

        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        var query = db.ChangeRequests.AsNoTracking()
            .Include(c => c.SubmittingTeam)
            .Include(c => c.CreatedByUser)
            .Include(c => c.ReferenceLinks)
            .Include(c => c.AffectedSystems).ThenInclude(s => s.ManagedSystem)
            .Include(c => c.AffectedSites).ThenInclude(s => s.Site)
            .Where(c => c.Status != ChangeStatus.Draft && c.Status != ChangeStatus.Canceled)
            .Where(c => c.PlannedStartUtc.HasValue && c.PlannedEndUtc.HasValue)
            .Where(c => c.PlannedEndUtc!.Value >= windowStart && c.PlannedStartUtc!.Value <= windowEnd);

        if (teamId.HasValue)
        {
            query = query.Where(c => c.SubmittingTeamId == teamId.Value);
        }

        if (systemId.HasValue)
        {
            var sysId = systemId.Value;
            query = query.Where(c => c.AffectedSystems.Any(s => s.ManagedSystemId == sysId));
        }

        if (siteId.HasValue)
        {
            var sId = siteId.Value;
            query = query.Where(c => c.AffectedSites.Any(s => s.SiteId == sId));
        }

        if (downtimeOnly)
        {
            query = query.Where(c => c.ImpactLevel != ImpactLevel.None);
        }

        var items = await query
            .OrderBy(c => c.PlannedStartUtc)
            .Take(500)
            .ToListAsync(ct);

        return items.Select(MapListItem).ToList();
    }

    public async Task<IReadOnlyList<ChangeListItemDto>> GetPendingFeedbackForTeamAsync(
        Guid teamId,
        CancellationToken ct = default)
    {
        var now = _clock.UtcNow;
        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        var items = await db.ChangeRequests.AsNoTracking()
            .Include(c => c.SubmittingTeam)
            .Include(c => c.CreatedByUser)
            .Include(c => c.ReferenceLinks)
            .Include(c => c.AffectedSystems).ThenInclude(s => s.ManagedSystem)
            .Include(c => c.AffectedSites).ThenInclude(s => s.Site)
            .Where(c => c.SubmittingTeamId == teamId
                && (c.Status == ChangeStatus.Approved || c.Status == ChangeStatus.Scheduled || c.Status == ChangeStatus.InReview)
                && c.PlannedEndUtc.HasValue
                && c.PlannedEndUtc.Value < now)
            .OrderBy(c => c.PlannedEndUtc)
            .ToListAsync(ct);

        return items.Select(MapListItem).ToList();
    }

    public async Task<ChangeDetailDto?> GetDetailAsync(Guid changeId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.ChangeRequests.AsNoTracking()
            .Include(c => c.SubmittingTeam)
            .Include(c => c.CreatedByUser)
            .Include(c => c.ReferenceLinks)
            .Include(c => c.AffectedSystems).ThenInclude(s => s.ManagedSystem)
            .Include(c => c.AffectedSites).ThenInclude(s => s.Site)
            .Include(c => c.Comments)
            .Include(c => c.AuditEvents)
            .FirstOrDefaultAsync(c => c.Id == changeId, ct);

        if (entity is null)
        {
            return null;
        }

        IReadOnlyList<DetectedConflict> conflicts = [];
        if (entity.PlannedStartUtc.HasValue && entity.PlannedEndUtc.HasValue)
        {
            conflicts = await CheckConflictsInternalAsync(
                db,
                entity.Id,
                entity.AffectedSystems.Select(s => s.ManagedSystemId).ToList(),
                entity.AffectedSites.Select(s => s.SiteId).ToList(),
                entity.PlannedStartUtc.Value,
                entity.PlannedEndUtc.Value,
                ct);
        }

        var audit = entity.AuditEvents
            .OrderByDescending(a => a.OccurredAtUtc)
            .Select(a => new AuditEventDto(
                a.Id,
                a.OccurredAtUtc,
                a.ActorDisplayName,
                a.ActorTeamName,
                a.EventType,
                a.Summary,
                a.DetailsJson))
            .ToList();

        var comments = entity.Comments
            .OrderBy(cm => cm.CreatedAtUtc)
            .Select(cm => new ChangeCommentDto(
                cm.Id,
                cm.ChangeRequestId,
                cm.AuthorUserId,
                cm.AuthorDisplayName,
                cm.AuthorTeamName,
                cm.Body,
                cm.CreatedAtUtc,
                cm.CabMeetingId))
            .ToList();

        return new ChangeDetailDto(
            MapListItem(entity),
            entity.StakeholdersToNotify,
            entity.FreezeExceptionReason,
            entity.IncidentReferenceUrl,
            entity.IncidentNotes,
            entity.AffectedSites.Select(s => s.SiteId).ToList(),
            audit,
            conflicts,
            comments);
    }

    public async Task<IReadOnlyList<DetectedConflict>> CheckConflictsAsync(
        Guid? selfChangeId,
        IReadOnlyCollection<Guid> affectedSystemIds,
        IReadOnlyCollection<Guid> affectedSiteIds,
        DateTime plannedStartUtc,
        DateTime plannedEndUtc,
        CancellationToken ct = default)
    {
        if (affectedSystemIds.Count == 0 || plannedEndUtc <= plannedStartUtc)
        {
            return [];
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await CheckConflictsInternalAsync(
            db, selfChangeId, affectedSystemIds, affectedSiteIds,
            plannedStartUtc, plannedEndUtc, ct);
    }

    public async Task<UrlMatchResult?> MatchReferenceUrlAsync(string url, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rules = await db.UrlMatchRules.AsNoTracking()
            .Where(r => r.IsActive)
            .ToListAsync(ct);

        return _urlMatcher.Match(url, rules);
    }

    internal async Task<IReadOnlyList<DetectedConflict>> CheckConflictsInternalAsync(
        IAppDbContext db,
        Guid? selfChangeId,
        IReadOnlyCollection<Guid> affectedSystemIds,
        IReadOnlyCollection<Guid> affectedSiteIds,
        DateTime plannedStartUtc,
        DateTime plannedEndUtc,
        CancellationToken ct)
    {
        var windowBufferStart = plannedStartUtc.AddHours(-12);
        var windowBufferEnd = plannedEndUtc.AddHours(12);

        var otherEntities = await db.ChangeRequests.AsNoTracking()
            .Include(c => c.SubmittingTeam)
            .Include(c => c.AffectedSystems).ThenInclude(s => s.ManagedSystem)
            .Where(c => c.PlannedStartUtc.HasValue && c.PlannedEndUtc.HasValue
                && c.PlannedStartUtc.Value < windowBufferEnd
                && c.PlannedEndUtc.Value > windowBufferStart
                && c.Status != ChangeStatus.Draft
                && c.Status != ChangeStatus.Canceled
                && c.Status != ChangeStatus.Deferred)
            .ToListAsync(ct);

        var candidates = otherEntities.Select(c => new ConflictCandidateChange(
            c.Id,
            c.Title,
            c.SubmittingTeam?.Name ?? string.Empty,
            c.AffectedSystems.Select(s => s.ManagedSystemId).ToList(),
            c.AffectedSystems.Select(s => s.ManagedSystem?.Code ?? string.Empty).Where(x => x.Length > 0).ToList(),
            c.PlannedStartUtc!.Value,
            c.PlannedEndUtc!.Value,
            c.Status)).ToList();

        var deps = await db.SystemDependencies.AsNoTracking().ToListAsync(ct);
        var codes = await db.ManagedSystems.AsNoTracking()
            .ToDictionaryAsync(s => s.Id, s => s.Code, ct);

        var freezes = await db.FreezeWindows.AsNoTracking()
            .Include(f => f.TargetSites)
            .Include(f => f.TargetSystems)
            .Where(f => f.IsActive && f.StartUtc < plannedEndUtc && f.EndUtc > plannedStartUtc)
            .ToListAsync(ct);

        return _conflictDetector.Detect(
            selfChangeId, affectedSystemIds, affectedSiteIds,
            plannedStartUtc, plannedEndUtc, candidates, deps, codes, freezes);
    }

    internal static ChangeListItemDto MapListItem(ChangeRequest c)
    {
        var affectedSystems = c.AffectedSystems
            .Where(s => s.ManagedSystem is not null)
            .OrderBy(s => s.ManagedSystem!.Code)
            .Select(s => new AffectedSystemRefDto(
                s.ManagedSystemId,
                s.ManagedSystem!.Code,
                s.ManagedSystem.Name,
                s.ManagedSystem.Criticality))
            .ToList();

        return new ChangeListItemDto(
            c.Id,
            c.Title,
            c.Summary,
            c.SubmittingTeamId,
            c.SubmittingTeam?.Name ?? "Unassigned",
            c.SubmittingTeam?.ShortCode ?? "UNASSIGNED",
            c.SubmittingTeam?.ColorHex ?? "#64748B",
            affectedSystems,
            c.Category,
            c.Status,
            c.PlannedStartUtc,
            c.PlannedEndUtc,
            c.ActualCompletedAtUtc,
            c.ImpactLevel,
            c.DowntimeMinutes,
            c.RiskLevel,
            c.TestStatus,
            c.RollbackCapability,
            c.RollbackNotes,
            c.DiscussionRequested,
            c.NeedsPostReview,
            c.CausedIncident,
            c.CreatedByUser?.DisplayName ?? string.Empty,
            c.CreatedAtUtc,
            c.ReferenceLinks.Select(l => new ReferenceLinkDto(
                l.Url,
                string.IsNullOrWhiteSpace(l.Label) ? UrlPatternMatcher.BuildFallbackLabel(l.Url) : l.Label)).ToList(),
            c.AffectedSites.Select(s => s.Site?.Name ?? string.Empty).Where(n => n.Length > 0).ToList(),
            c.CreatedByUserId,
            c.ExternalIntegrationId,
            c.ExternalDisplayKey,
            c.ExternalStatus);
    }
}

/// <summary>
/// Executes change lifecycle commands and writes append-only audit trail records.
/// </summary>
public sealed class ChangeCommandService
{
    private readonly IAppDbContextFactory _dbFactory;
    private readonly ChangeQueryService _queryService;
    private readonly ChangeStateMachine _stateMachine;
    private readonly IAuditWriter _auditWriter;
    private readonly IDateTimeProvider _clock;
    private readonly ChangeSchedulingOptions _schedulingOptions;

    public ChangeCommandService(
        IAppDbContextFactory dbFactory,
        ChangeQueryService queryService,
        ChangeStateMachine stateMachine,
        IAuditWriter auditWriter,
        IDateTimeProvider clock,
        IOptions<ChangeSchedulingOptions>? schedulingOptions = null)
    {
        _dbFactory = dbFactory;
        _queryService = queryService;
        _stateMachine = stateMachine;
        _auditWriter = auditWriter;
        _clock = clock;
        _schedulingOptions = schedulingOptions?.Value ?? new ChangeSchedulingOptions();
    }

    public async Task<SaveChangeResult> SaveAsync(
        SaveChangeRequest request,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.TeamMember)
        {
            return new SaveChangeResult(false, null, ["You do not have permission to create or edit changes."], []);
        }

        var isNew = !request.Id.HasValue;
        if (isNew)
        {
            if (!actor.CanManageAllTeams && !actor.TeamId.HasValue)
            {
                return new SaveChangeResult(false, null, ["Your account is not assigned to a team. Contact an administrator."], []);
            }

            if (!actor.CanManageTeam(request.SubmittingTeamId))
            {
                return new SaveChangeResult(false, null, ["You can only create changes for your own team."], []);
            }
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        ChangeRequest? existingEntity = null;
        if (!isNew)
        {
            existingEntity = await db.ChangeRequests
                .Include(c => c.AffectedSystems)
                .Include(c => c.AffectedSites)
                .Include(c => c.ReferenceLinks)
                .FirstOrDefaultAsync(c => c.Id == request.Id!.Value, ct);

            if (existingEntity is null)
            {
                return new SaveChangeResult(false, null, ["Change not found."], []);
            }

            if (existingEntity.Status is ChangeStatus.Approved or ChangeStatus.Completed or ChangeStatus.RolledBack or ChangeStatus.Canceled)
            {
                return new SaveChangeResult(false, null, ["Approved or closed changes cannot be edited directly."], []);
            }

            if (existingEntity.SubmittingTeamId.HasValue && !actor.CanManageTeam(existingEntity.SubmittingTeamId.Value))
            {
                return new SaveChangeResult(false, null, ["You can only edit or schedule changes belonging to your own team."], []);
            }

            if (!existingEntity.SubmittingTeamId.HasValue && !actor.CanCreateOwnTeamItems)
            {
                return new SaveChangeResult(false, null, ["Your account is not assigned to a team. Contact an administrator."], []);
            }

            if (request.SubmittingTeamId == Guid.Empty)
            {
                return new SaveChangeResult(false, null, ["Select a submitting team."], []);
            }

            if (!actor.CanManageTeam(request.SubmittingTeamId))
            {
                return new SaveChangeResult(false, null, ["You cannot reassign a change to another team."], []);
            }
        }

        var systemIds = request.AffectedSystemIds.Where(id => id != Guid.Empty).Distinct().ToList();
        var systems = await db.ManagedSystems.AsNoTracking()
            .Where(s => systemIds.Contains(s.Id))
            .ToListAsync(ct);

        if (systems.Count == 0)
        {
            return new SaveChangeResult(false, null, ["Select at least one valid affected system."], []);
        }

        var highestCriticality = systems.Max(s => s.Criticality);
        var systemCodes = string.Join(", ", systems.Select(s => s.Code).OrderBy(c => c));

        var plannedStartUtc = request.PlannedStartUtc.HasValue
            ? DateTime.SpecifyKind(request.PlannedStartUtc.Value, DateTimeKind.Utc)
            : (DateTime?)null;
        var plannedEndUtc = request.PlannedEndUtc.HasValue
            ? DateTime.SpecifyKind(request.PlannedEndUtc.Value, DateTimeKind.Utc)
            : (DateTime?)null;

        if (_schedulingOptions.DateMode == ChangeDateMode.DateOnly && plannedStartUtc.HasValue)
        {
            var dayUtc = DateTime.SpecifyKind(plannedStartUtc.Value.Date, DateTimeKind.Utc);
            plannedStartUtc = dayUtc;
            plannedEndUtc = dayUtc.AddDays(1);
        }

        IReadOnlyList<DetectedConflict> conflicts = [];
        if (plannedStartUtc.HasValue && plannedEndUtc.HasValue)
        {
            conflicts = await _queryService.CheckConflictsInternalAsync(
                db,
                request.Id,
                systemIds,
                request.AffectedSiteIds,
                plannedStartUtc.Value,
                plannedEndUtc.Value,
                ct);
        }

        var hasHardFreeze = conflicts.Any(c => c.IsHardFreeze);
        var validation = _stateMachine.Validate(new ChangeValidationInput(
            request.Title,
            request.Summary,
            systemIds,
            request.Category,
            request.SaveAsDraft,
            plannedStartUtc,
            plannedEndUtc,
            request.ImpactLevel,
            request.DowntimeMinutes,
            request.RiskLevel,
            request.RollbackCapability,
            request.RollbackNotes,
            request.FreezeExceptionReason),
            highestCriticality,
            hasHardFreeze,
            _schedulingOptions.DateOptional);

        if (!validation.IsValid)
        {
            return new SaveChangeResult(false, null, validation.Errors, conflicts);
        }

        var invalidLinks = request.ReferenceLinks
            .Where(l => !string.IsNullOrWhiteSpace(l.Url) && !UrlSafetyValidator.IsSafeHttpUrl(l.Url))
            .Select(l => l.Url.Trim())
            .ToList();
        if (invalidLinks.Count > 0)
        {
            return new SaveChangeResult(false, null, ["Reference links must use absolute http:// or https:// URLs."], conflicts);
        }

        if (!isNew)
        {
            var candidateStatus = request.SaveAsDraft
                ? ChangeStatus.Draft
                : (existingEntity!.Status == ChangeStatus.InReview ? ChangeStatus.InReview : ChangeStatus.Scheduled);
            if (!_stateMachine.CanTransition(existingEntity!.Status, candidateStatus, request.Category))
            {
                return new SaveChangeResult(false, null, [$"Cannot transition change from {existingEntity.Status} to {candidateStatus}."], conflicts);
            }
        }

        var now = _clock.UtcNow;
        var targetSiteIds = request.AffectedSiteIds.Where(id => id != Guid.Empty).Distinct().ToList();
        var targetSystemSet = systemIds.ToHashSet();
        var targetSiteSet = targetSiteIds.ToHashSet();

        ChangeRequest entity;
        if (isNew)
        {
            entity = new ChangeRequest
            {
                Id = Guid.NewGuid(),
                CreatedByUserId = actor.UserId,
                CreatedAtUtc = now
            };
            db.ChangeRequests.Add(entity);
        }
        else
        {
            entity = existingEntity!;

            var removedSystems = entity.AffectedSystems
                .Where(s => !targetSystemSet.Contains(s.ManagedSystemId))
                .ToList();
            if (removedSystems.Count > 0)
            {
                db.ChangeAffectedSystems.RemoveRange(removedSystems);
            }

            var removedSites = entity.AffectedSites
                .Where(s => !targetSiteSet.Contains(s.SiteId))
                .ToList();
            if (removedSites.Count > 0)
            {
                db.ChangeAffectedSites.RemoveRange(removedSites);
            }

            var oldLinks = entity.ReferenceLinks.ToList();
            if (oldLinks.Count > 0)
            {
                db.ChangeReferenceLinks.RemoveRange(oldLinks);
            }
        }

        var previousStatus = entity.Status;
        var targetStatus = request.SaveAsDraft
            ? ChangeStatus.Draft
            : (!isNew && previousStatus == ChangeStatus.InReview ? ChangeStatus.InReview : ChangeStatus.Scheduled);

        entity.Title = request.Title.Trim();
        entity.Summary = request.Summary.Trim();
        entity.SubmittingTeamId = request.SubmittingTeamId;
        entity.Category = request.Category;
        entity.Status = targetStatus;
        entity.PlannedStartUtc = plannedStartUtc;
        entity.PlannedEndUtc = plannedEndUtc;
        entity.ImpactLevel = request.ImpactLevel;
        entity.DowntimeMinutes = request.ImpactLevel == ImpactLevel.None ? 0 : request.DowntimeMinutes;
        entity.RiskLevel = request.RiskLevel;
        entity.TestStatus = request.TestStatus;
        entity.RollbackCapability = request.RollbackCapability;
        entity.RollbackNotes = request.RollbackNotes.Trim();
        entity.StakeholdersToNotify = request.StakeholdersToNotify.Trim();
        entity.FreezeExceptionReason = request.FreezeExceptionReason.Trim();
        entity.UpdatedAtUtc = now;

        if (request.Category == ChangeCategory.Emergency)
        {
            entity.NeedsPostReview = true;
        }

        var existingSystemIds = entity.AffectedSystems.Select(s => s.ManagedSystemId).ToHashSet();
        foreach (var sysId in systemIds.Where(id => !existingSystemIds.Contains(id)))
        {
            db.ChangeAffectedSystems.Add(new ChangeAffectedSystem
            {
                ChangeRequestId = entity.Id,
                ManagedSystemId = sysId
            });
        }

        var existingSiteIds = entity.AffectedSites.Select(s => s.SiteId).ToHashSet();
        foreach (var siteId in targetSiteIds.Where(id => !existingSiteIds.Contains(id)))
        {
            db.ChangeAffectedSites.Add(new ChangeAffectedSite
            {
                ChangeRequestId = entity.Id,
                SiteId = siteId
            });
        }

        foreach (var link in request.ReferenceLinks.Where(l => !string.IsNullOrWhiteSpace(l.Url)))
        {
            var cleanUrl = link.Url.Trim();
            var label = string.IsNullOrWhiteSpace(link.Label)
                ? UrlPatternMatcher.BuildFallbackLabel(cleanUrl)
                : link.Label.Trim();

            db.ChangeReferenceLinks.Add(new ChangeReferenceLink
            {
                ChangeRequestId = entity.Id,
                Url = cleanUrl,
                Label = label
            });
        }

        if (isNew)
        {
            _auditWriter.Record(
                db,
                AuditEventType.Created,
                nameof(ChangeRequest),
                entity.Id,
                actor,
                $"Change created in status {entity.Status} for {systemCodes}",
                changeRequestId: entity.Id,
                details: new { entity.Title, Systems = systemCodes, Category = entity.Category.ToString(), Status = entity.Status.ToString() });
        }
        else
        {
            var eventType = previousStatus != entity.Status ? AuditEventType.StatusChanged : AuditEventType.Updated;
            var summary = previousStatus != entity.Status
                ? $"Status changed from {previousStatus} to {entity.Status}"
                : $"Change details updated for {systemCodes}";

            _auditWriter.Record(
                db,
                eventType,
                nameof(ChangeRequest),
                entity.Id,
                actor,
                summary,
                changeRequestId: entity.Id,
                details: new { PreviousStatus = previousStatus.ToString(), NewStatus = entity.Status.ToString(), Systems = systemCodes });
        }

        if (!request.SaveAsDraft && hasHardFreeze && !string.IsNullOrWhiteSpace(entity.FreezeExceptionReason))
        {
            _auditWriter.Record(
                db,
                AuditEventType.FreezeExceptionRequested,
                nameof(ChangeRequest),
                entity.Id,
                actor,
                $"Freeze exception requested: {entity.FreezeExceptionReason}",
                changeRequestId: entity.Id);
        }

        await db.SaveChangesAsync(ct);
        return new SaveChangeResult(true, entity.Id, [], conflicts);
    }

    public async Task<Guid?> DuplicateAsync(Guid sourceChangeId, CurrentUserInfo actor, CancellationToken ct = default)
    {
        if (!actor.CanCreateOwnTeamItems)
        {
            return null;
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var source = await db.ChangeRequests.AsNoTracking()
            .Include(c => c.AffectedSystems)
            .Include(c => c.AffectedSites)
            .FirstOrDefaultAsync(c => c.Id == sourceChangeId, ct);

        if (source is null)
        {
            return null;
        }

        var clone = new ChangeRequest
        {
            Id = Guid.NewGuid(),
            Title = $"{source.Title} (Copy)",
            Summary = source.Summary,
            SubmittingTeamId = actor.CanManageAllTeams ? (actor.TeamId ?? source.SubmittingTeamId) : actor.TeamId!.Value,
            Category = source.Category,
            Status = ChangeStatus.Draft,
            ImpactLevel = source.ImpactLevel,
            DowntimeMinutes = source.DowntimeMinutes,
            RiskLevel = source.RiskLevel,
            TestStatus = source.TestStatus,
            RollbackCapability = source.RollbackCapability,
            RollbackNotes = source.RollbackNotes,
            StakeholdersToNotify = source.StakeholdersToNotify,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = _clock.UtcNow,
            UpdatedAtUtc = _clock.UtcNow
        };

        foreach (var sys in source.AffectedSystems)
        {
            clone.AffectedSystems.Add(new ChangeAffectedSystem { ChangeRequestId = clone.Id, ManagedSystemId = sys.ManagedSystemId });
        }

        foreach (var site in source.AffectedSites)
        {
            clone.AffectedSites.Add(new ChangeAffectedSite { ChangeRequestId = clone.Id, SiteId = site.SiteId });
        }

        db.ChangeRequests.Add(clone);
        _auditWriter.Record(
            db,
            AuditEventType.Created,
            nameof(ChangeRequest),
            clone.Id,
            actor,
            $"Duplicated from change {source.Id:D}",
            changeRequestId: clone.Id);

        await db.SaveChangesAsync(ct);
        return clone.Id;
    }

    public async Task<(bool Success, string? Error)> SubmitOutcomeAsync(
        SubmitOutcomeRequest request,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.ChangeRequests.FirstOrDefaultAsync(c => c.Id == request.ChangeId, ct);
        if (entity is null)
        {
            return (false, "Change not found.");
        }

        if (entity.SubmittingTeamId.HasValue)
        {
            if (!actor.CanManageTeam(entity.SubmittingTeamId.Value))
            {
                return (false, "You can only record outcomes for changes belonging to your own team.");
            }
        }
        else if (!actor.CanCreateOwnTeamItems)
        {
            return (false, "You do not have permission to update this unassigned draft.");
        }

        var now = _clock.UtcNow;
        var previousStatus = entity.Status;

        if (!_stateMachine.CanTransition(previousStatus, request.Outcome, entity.Category))
        {
            var message = request.Outcome is ChangeStatus.Completed or ChangeStatus.RolledBack
                ? "Normal and Emergency changes must be approved before they can be marked as completed or rolled back."
                : $"Cannot transition change from {previousStatus} to {request.Outcome}.";
            return (false, message);
        }

        if (request.Outcome == ChangeStatus.Scheduled)
        {
            if (!request.NewPlannedStartUtc.HasValue || !request.NewPlannedEndUtc.HasValue
                || request.NewPlannedEndUtc <= request.NewPlannedStartUtc)
            {
                return (false, "Provide a valid new planned start and end window.");
            }

            entity.PlannedStartUtc = DateTime.SpecifyKind(request.NewPlannedStartUtc.Value, DateTimeKind.Utc);
            entity.PlannedEndUtc = DateTime.SpecifyKind(request.NewPlannedEndUtc.Value, DateTimeKind.Utc);
            entity.Status = ChangeStatus.Scheduled;
            entity.UpdatedAtUtc = now;

            _auditWriter.Record(
                db,
                AuditEventType.StatusChanged,
                nameof(ChangeRequest),
                entity.Id,
                actor,
                $"Rescheduled from {previousStatus} to {entity.PlannedStartUtc:yyyy-MM-dd HH:mm} UTC",
                changeRequestId: entity.Id);
        }
        else if (request.Outcome == ChangeStatus.Completed)
        {
            entity.Status = ChangeStatus.Completed;
            entity.ActualCompletedAtUtc = now;
            entity.UpdatedAtUtc = now;
            _auditWriter.Record(
                db,
                AuditEventType.Completed,
                nameof(ChangeRequest),
                entity.Id,
                actor,
                "Marked as completed",
                changeRequestId: entity.Id);
        }
        else if (request.Outcome == ChangeStatus.RolledBack)
        {
            if (string.IsNullOrWhiteSpace(request.Reason))
            {
                return (false, "A short rollback reason is required.");
            }

            entity.Status = ChangeStatus.RolledBack;
            entity.ActualCompletedAtUtc = now;
            entity.NeedsPostReview = true;
            entity.UpdatedAtUtc = now;
            _auditWriter.Record(
                db,
                AuditEventType.RolledBack,
                nameof(ChangeRequest),
                entity.Id,
                actor,
                $"Rolled back: {request.Reason.Trim()}",
                changeRequestId: entity.Id);
        }
        else if (request.Outcome == ChangeStatus.Canceled)
        {
            entity.Status = ChangeStatus.Canceled;
            entity.UpdatedAtUtc = now;
            _auditWriter.Record(
                db,
                AuditEventType.Canceled,
                nameof(ChangeRequest),
                entity.Id,
                actor,
                string.IsNullOrWhiteSpace(request.Reason) ? "Change canceled" : $"Canceled: {request.Reason.Trim()}",
                changeRequestId: entity.Id);
        }
        else
        {
            return (false, "Unsupported outcome transition.");
        }

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task<bool> ToggleDiscussionRequestedAsync(
        Guid changeId,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.TeamMember)
        {
            return false;
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.ChangeRequests.FirstOrDefaultAsync(c => c.Id == changeId, ct);
        if (entity is null) return false;

        entity.DiscussionRequested = !entity.DiscussionRequested;
        entity.UpdatedAtUtc = _clock.UtcNow;

        _auditWriter.Record(
            db,
            AuditEventType.Updated,
            nameof(ChangeRequest),
            entity.Id,
            actor,
            entity.DiscussionRequested ? "Discussion requested" : "Discussion request cleared",
            changeRequestId: entity.Id);

        await db.SaveChangesAsync(ct);
        return entity.DiscussionRequested;
    }

    public async Task<(bool Success, ChangeCommentDto? Comment, string? Error)> AddCommentAsync(
        Guid changeId,
        string body,
        CurrentUserInfo actor,
        Guid? cabMeetingId = null,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.TeamMember)
        {
            return (false, null, "You do not have permission to add comments.");
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            return (false, null, "Comment text is required.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var exists = await db.ChangeRequests.AnyAsync(c => c.Id == changeId, ct);
        if (!exists)
        {
            return (false, null, "Change not found.");
        }

        var now = _clock.UtcNow;
        var cleanBody = body.Trim();
        var comment = new ChangeComment
        {
            Id = Guid.NewGuid(),
            ChangeRequestId = changeId,
            AuthorUserId = actor.UserId,
            AuthorDisplayName = actor.DisplayName,
            AuthorTeamName = actor.TeamName,
            Body = cleanBody,
            CreatedAtUtc = now,
            CabMeetingId = cabMeetingId
        };

        db.ChangeComments.Add(comment);
        var preview = cleanBody.Length > 120 ? cleanBody[..117] + "..." : cleanBody;
        _auditWriter.Record(
            db,
            AuditEventType.CommentAdded,
            nameof(ChangeRequest),
            changeId,
            actor,
            $"Comment added: {preview}",
            changeRequestId: changeId,
            cabMeetingId: cabMeetingId);

        await db.SaveChangesAsync(ct);

        var dto = new ChangeCommentDto(
            comment.Id,
            comment.ChangeRequestId,
            comment.AuthorUserId,
            comment.AuthorDisplayName,
            comment.AuthorTeamName,
            comment.Body,
            comment.CreatedAtUtc,
            comment.CabMeetingId);

        return (true, dto, null);
    }

    public async Task<(bool Success, string? Error)> ClaimUnassignedDraftAsync(
        Guid changeId,
        Guid? targetTeamId,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (!actor.CanCreateOwnTeamItems)
        {
            return (false, "Your account must be assigned to a team to claim drafts.");
        }

        var effectiveTeamId = targetTeamId ?? actor.TeamId;
        if (!effectiveTeamId.HasValue || effectiveTeamId.Value == Guid.Empty)
        {
            return (false, "Select a team to claim this draft.");
        }

        if (!actor.CanManageTeam(effectiveTeamId.Value))
        {
            return (false, "You can only claim drafts for your own team.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.ChangeRequests.FirstOrDefaultAsync(c => c.Id == changeId, ct);
        if (entity is null)
        {
            return (false, "Change draft not found.");
        }

        if (entity.SubmittingTeamId.HasValue)
        {
            return (false, "This draft has already been assigned to a team.");
        }

        var team = await db.Teams.AsNoTracking().FirstOrDefaultAsync(t => t.Id == effectiveTeamId.Value && t.IsActive, ct);
        if (team is null)
        {
            return (false, "Target team not found or inactive.");
        }

        entity.SubmittingTeamId = team.Id;
        entity.UpdatedAtUtc = _clock.UtcNow;

        _auditWriter.Record(
            db,
            AuditEventType.Updated,
            nameof(ChangeRequest),
            entity.Id,
            actor,
            $"Unassigned draft claimed for team {team.Name}",
            changeRequestId: entity.Id,
            details: new { TeamId = team.Id, TeamCode = team.ShortCode });

        await db.SaveChangesAsync(ct);
        return (true, null);
    }
}

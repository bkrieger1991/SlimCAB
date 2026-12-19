using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;
using CabMeetingEntity = SlimCAB.Domain.Entities.CabMeeting;

namespace SlimCAB.Application.Features.CabMeeting;

/// <summary>
/// Orchestrates live CAB meetings, spotlight navigation, decisions, team checks, and minutes snapshots.
/// </summary>
public sealed class CabMeetingService
{
    private readonly IAppDbContextFactory _dbFactory;
    private readonly CabAgendaBuilder _agendaBuilder;
    private readonly ChangeQueryService _changeQueryService;
    private readonly IAuditWriter _auditWriter;
    private readonly IMeetingSyncService _syncService;
    private readonly IDateTimeProvider _clock;
    private readonly SecurityOptions _securityOptions;
    private readonly ChangeSchedulingOptions _schedulingOptions;

    public CabMeetingService(
        IAppDbContextFactory dbFactory,
        CabAgendaBuilder agendaBuilder,
        ChangeQueryService changeQueryService,
        IAuditWriter auditWriter,
        IMeetingSyncService syncService,
        IDateTimeProvider clock,
        IOptions<SecurityOptions>? securityOptions = null,
        IOptions<ChangeSchedulingOptions>? schedulingOptions = null)
    {
        _dbFactory = dbFactory;
        _agendaBuilder = agendaBuilder;
        _changeQueryService = changeQueryService;
        _auditWriter = auditWriter;
        _syncService = syncService;
        _clock = clock;
        _securityOptions = securityOptions?.Value ?? new SecurityOptions();
        _schedulingOptions = schedulingOptions?.Value ?? new ChangeSchedulingOptions();
    }

    public async Task<CabMeetingDetailDto?> GetActiveMeetingAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var active = await db.CabMeetings.AsNoTracking()
            .Where(m => m.Status == CabMeetingStatus.InProgress)
            .OrderByDescending(m => m.StartedAtUtc)
            .Select(m => (Guid?)m.Id)
            .FirstOrDefaultAsync(ct);

        return active.HasValue ? await GetMeetingByIdAsync(active.Value, ct) : null;
    }

    public async Task<IReadOnlyList<CabMeetingSummaryDto>> GetPastMeetingsAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.CabMeetings.AsNoTracking()
            .Where(m => m.Status == CabMeetingStatus.Closed)
            .OrderByDescending(m => m.ClosedAtUtc ?? m.ScheduledAtUtc)
            .Take(25)
            .Select(m => new CabMeetingSummaryDto(
                m.Id,
                m.ScheduledAtUtc,
                m.ClosedAtUtc,
                m.Status,
                m.Items.Count,
                m.Items.Count(i => i.Decision == CabItemDecision.Approved)))
            .ToListAsync(ct);
    }

    public async Task<CabMeetingDetailDto?> GetMeetingByIdAsync(Guid meetingId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var meeting = await db.CabMeetings.AsNoTracking()
            .Include(m => m.Items).ThenInclude(i => i.ChangeRequest!).ThenInclude(c => c.SubmittingTeam)
            .Include(m => m.Items).ThenInclude(i => i.ChangeRequest!).ThenInclude(c => c.AffectedSystems).ThenInclude(s => s.ManagedSystem!).ThenInclude(ms => ms.ChecklistItems)
            .Include(m => m.Items).ThenInclude(i => i.ChangeRequest!).ThenInclude(c => c.CreatedByUser)
            .Include(m => m.Items).ThenInclude(i => i.ChangeRequest!).ThenInclude(c => c.ReferenceLinks)
            .Include(m => m.Items).ThenInclude(i => i.ChangeRequest!).ThenInclude(c => c.AffectedSites).ThenInclude(s => s.Site)
            .Include(m => m.Items).ThenInclude(i => i.ChangeRequest!).ThenInclude(c => c.Comments)
            .Include(m => m.TeamAttendances).ThenInclude(a => a.Team)
            .FirstOrDefaultAsync(m => m.Id == meetingId, ct);

        if (meeting is null) return null;

        var items = meeting.Items
            .OrderBy(i => i.SortOrder)
            .Select(i =>
            {
                var cr = i.ChangeRequest!;
                var checklist = BuildDeduplicatedChecklist(cr);
                var checkedItems = DeserializeChecklist(i.CheckedChecklistItemsJson);
                var comments = cr.Comments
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

                return new CabMeetingItemDto(
                    i.Id,
                    i.ChangeRequestId,
                    i.SortOrder,
                    i.Section,
                    i.Decision,
                    SplitCsv(i.ConditionsCsv),
                    i.ModeratorNotes,
                    SplitCsv(i.ClarificationTeamsCsv),
                    ChangeQueryService.MapListItem(cr),
                    checklist,
                    checkedItems,
                    comments);
            })
            .ToList();

        var attendances = meeting.TeamAttendances
            .Where(a => a.Team is not null)
            .OrderBy(a => a.Team!.Name)
            .Select(a =>
            {
                var teamItems = items.Where(i => i.Change.SubmittingTeamId == a.TeamId).ToList();
                return new TeamAttendanceDto(
                    a.TeamId,
                    a.Team!.Name,
                    a.Team.ShortCode,
                    a.Team.ColorHex,
                    teamItems.Count,
                    teamItems.Count(i => i.Decision == CabItemDecision.Pending),
                    a.ConfirmedNoChanges);
            })
            .ToList();

        return new CabMeetingDetailDto(
            meeting.Id,
            meeting.ScheduledAtUtc,
            meeting.StartedAtUtc,
            meeting.ClosedAtUtc,
            meeting.Status,
            meeting.CurrentItemId,
            meeting.TimeboxSecondsPerItem,
            meeting.Notes,
            meeting.SummaryMarkdownSnapshot,
            meeting.SummaryPlainTextSnapshot,
            items,
            attendances);
    }

    public async Task<CabMeetingPreviewDto> GetUpcomingAgendaPreviewAsync(
        bool groupByTeam = false,
        CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var now = _clock.UtcNow;
        var (entities, orderedAgenda) = await BuildAgendaCandidatesAsync(db, now, groupByTeam, includeFullDetails: true, ct);

        var entityMap = entities.ToDictionary(c => c.Id);
        var items = orderedAgenda
            .Select(entry => new CabAgendaPreviewItemDto(
                entry.Section,
                ChangeQueryService.MapListItem(entityMap[entry.ChangeId])))
            .ToList();

        return new CabMeetingPreviewDto(
            items.Count,
            items.Count(i => i.Section == CabAgendaSections.PendingOutcomes),
            items.Count(i => i.Section == CabAgendaSections.EmergencyReviews),
            items.Count(i => i.Section == CabAgendaSections.ScheduledChanges),
            items.Count(i => i.Section == CabAgendaSections.ForInformationOnly),
            items.Count(i => !i.Change.PlannedStartUtc.HasValue),
            items);
    }

    public async Task<Guid> StartMeetingAsync(
        int timeboxSecondsPerItem,
        bool groupByTeam,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.Moderator)
        {
            throw new UnauthorizedAccessException("Moderator or Admin role is required to start a CAB meeting.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        var existingActive = await db.CabMeetings
            .FirstOrDefaultAsync(m => m.Status == CabMeetingStatus.InProgress, ct);
        if (existingActive is not null)
        {
            return existingActive.Id;
        }

        var now = _clock.UtcNow;
        var (candidateEntities, orderedAgenda) = await BuildAgendaCandidatesAsync(db, now, groupByTeam, includeFullDetails: false, ct);
        var meeting = new CabMeetingEntity
        {
            Id = Guid.NewGuid(),
            ScheduledAtUtc = now,
            StartedAtUtc = now,
            Status = CabMeetingStatus.InProgress,
            TimeboxSecondsPerItem = timeboxSecondsPerItem > 0 ? timeboxSecondsPerItem : 0,
            StartedByUserId = actor.UserId
        };

        foreach (var entry in orderedAgenda)
        {
            var item = new CabMeetingItem
            {
                Id = Guid.NewGuid(),
                CabMeetingId = meeting.Id,
                ChangeRequestId = entry.ChangeId,
                SortOrder = entry.SortOrder,
                Section = entry.Section,
                Decision = CabItemDecision.Pending
            };
            meeting.Items.Add(item);

            var change = candidateEntities.First(c => c.Id == entry.ChangeId);
            if (change.Status == ChangeStatus.Scheduled)
            {
                change.Status = ChangeStatus.InReview;
            }
        }

        meeting.CurrentItemId = meeting.Items.OrderBy(i => i.SortOrder).FirstOrDefault()?.Id;

        var activeTeams = await db.Teams.Where(t => t.IsActive).ToListAsync(ct);
        foreach (var team in activeTeams)
        {
            meeting.TeamAttendances.Add(new CabMeetingTeamAttendance
            {
                Id = Guid.NewGuid(),
                CabMeetingId = meeting.Id,
                TeamId = team.Id,
                ConfirmedNoChanges = false
            });
        }

        db.CabMeetings.Add(meeting);
        _auditWriter.Record(
            db,
            AuditEventType.MeetingStarted,
            nameof(CabMeetingEntity),
            meeting.Id,
            actor,
            $"CAB meeting started with {meeting.Items.Count} agenda item(s)",
            cabMeetingId: meeting.Id);

        await db.SaveChangesAsync(ct);
        _syncService.Publish(new MeetingSyncEvent(meeting.Id, "MeetingStarted", meeting.CurrentItemId));
        return meeting.Id;
    }

    public async Task SetCurrentItemAsync(Guid meetingId, Guid itemId, CurrentUserInfo actor, CancellationToken ct = default)
    {
        if (actor is null || actor.Role < UserRole.Moderator)
        {
            throw new UnauthorizedAccessException("Moderator or Admin role is required to navigate the CAB meeting.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var meeting = await db.CabMeetings.FirstOrDefaultAsync(m => m.Id == meetingId && m.Status == CabMeetingStatus.InProgress, ct);
        if (meeting is null) return;

        meeting.CurrentItemId = itemId;
        await db.SaveChangesAsync(ct);
        _syncService.Publish(new MeetingSyncEvent(meetingId, "FocusChanged", itemId));
    }

    public async Task<RecordCabDecisionResult> RecordDecisionAsync(
        RecordCabDecisionRequest request,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.Moderator)
        {
            return new RecordCabDecisionResult(false, null, "Moderator or Admin role is required to record CAB decisions.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var meeting = await db.CabMeetings
            .Include(m => m.Items)
            .FirstOrDefaultAsync(m => m.Id == request.MeetingId && m.Status == CabMeetingStatus.InProgress, ct);

        var item = meeting?.Items.FirstOrDefault(i => i.Id == request.ItemId);
        if (meeting is null || item is null) return new RecordCabDecisionResult(false, null, "Meeting item not found.");

        var change = await db.ChangeRequests.FirstOrDefaultAsync(c => c.Id == item.ChangeRequestId, ct);
        if (change is null) return new RecordCabDecisionResult(false, null, "Change request not found.");

        if (_securityOptions.EnforceFourEyesPrinciple
            && request.Decision == CabItemDecision.Approved
            && change.Category != ChangeCategory.Standard
            && item.Section != CabAgendaSections.PendingOutcomes
            && change.CreatedByUserId == actor.UserId)
        {
            return new RecordCabDecisionResult(
                false,
                null,
                "Four-eyes policy is active: another moderator must approve changes you created.");
        }

        var now = _clock.UtcNow;
        item.Decision = request.Decision;
        item.ConditionsCsv = string.Join(" | ", request.Conditions.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()));
        item.ModeratorNotes = request.ModeratorNotes.Trim();
        item.ClarificationTeamsCsv = string.Join(", ", request.ClarificationTeams.Where(t => !string.IsNullOrWhiteSpace(t)));
        item.DecidedAtUtc = now;

        AuditEventType auditType;
        string summary;

        if (item.Section == CabAgendaSections.PendingOutcomes && request.Decision == CabItemDecision.Approved)
        {
            change.Status = ChangeStatus.Completed;
            change.ActualCompletedAtUtc ??= now;
            auditType = AuditEventType.Completed;
            summary = "Pending outcome confirmed as Completed in CAB meeting";
        }
        else if (request.Decision == CabItemDecision.Approved)
        {
            if (change.Status is ChangeStatus.Scheduled or ChangeStatus.InReview or ChangeStatus.NeedsClarification)
            {
                change.Status = ChangeStatus.Approved;
            }
            change.NeedsPostReview = false;
            auditType = AuditEventType.Approved;
            summary = string.IsNullOrWhiteSpace(item.ConditionsCsv)
                ? "Approved in CAB meeting"
                : $"Approved with conditions: {item.ConditionsCsv}";
        }
        else if (request.Decision == CabItemDecision.NeedsClarification)
        {
            if (string.IsNullOrWhiteSpace(request.ModeratorNotes))
            {
                return new RecordCabDecisionResult(false, null, "A clarification comment is required.");
            }

            change.Status = ChangeStatus.NeedsClarification;
            auditType = AuditEventType.NeedsClarification;
            var teamsSuffix = string.IsNullOrWhiteSpace(item.ClarificationTeamsCsv)
                ? string.Empty
                : $" ({item.ClarificationTeamsCsv})";
            summary = $"Clarification requested{teamsSuffix}: {item.ModeratorNotes}";

            var commentBody = string.IsNullOrWhiteSpace(item.ClarificationTeamsCsv)
                ? $"[Clarification requested] {item.ModeratorNotes}"
                : $"[Clarification requested — Teams: {item.ClarificationTeamsCsv}] {item.ModeratorNotes}";

            db.ChangeComments.Add(new ChangeComment
            {
                Id = Guid.NewGuid(),
                ChangeRequestId = change.Id,
                AuthorUserId = actor.UserId,
                AuthorDisplayName = actor.DisplayName,
                AuthorTeamName = actor.TeamName,
                Body = commentBody,
                CreatedAtUtc = now,
                CabMeetingId = meeting.Id
            });
        }
        else
        {
            change.Status = ChangeStatus.Deferred;
            auditType = AuditEventType.Deferred;
            summary = $"Deferred in CAB meeting: {item.ModeratorNotes}".TrimEnd(':', ' ');

            if (!string.IsNullOrWhiteSpace(item.ModeratorNotes))
            {
                db.ChangeComments.Add(new ChangeComment
                {
                    Id = Guid.NewGuid(),
                    ChangeRequestId = change.Id,
                    AuthorUserId = actor.UserId,
                    AuthorDisplayName = actor.DisplayName,
                    AuthorTeamName = actor.TeamName,
                    Body = $"[Deferred] {item.ModeratorNotes}",
                    CreatedAtUtc = now,
                    CabMeetingId = meeting.Id
                });
            }
        }

        change.UpdatedAtUtc = now;
        _auditWriter.Record(db, auditType, nameof(ChangeRequest), change.Id, actor, summary,
            changeRequestId: change.Id, cabMeetingId: meeting.Id);

        var nextPending = meeting.Items
            .Where(i => i.SortOrder > item.SortOrder && i.Decision == CabItemDecision.Pending)
            .OrderBy(i => i.SortOrder)
            .FirstOrDefault()
            ?? meeting.Items.Where(i => i.Decision == CabItemDecision.Pending).OrderBy(i => i.SortOrder).FirstOrDefault();

        meeting.CurrentItemId = nextPending?.Id ?? item.Id;

        await db.SaveChangesAsync(ct);
        _syncService.Publish(new MeetingSyncEvent(meeting.Id, "ItemDecided", meeting.CurrentItemId));
        return new RecordCabDecisionResult(true, meeting.CurrentItemId);
    }

    public async Task<int> ApproveRemainingStandardAsync(
        Guid meetingId,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.Moderator)
        {
            throw new UnauthorizedAccessException("Moderator or Admin role is required to approve changes.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var meeting = await db.CabMeetings
            .Include(m => m.Items).ThenInclude(i => i.ChangeRequest)
            .FirstOrDefaultAsync(m => m.Id == meetingId && m.Status == CabMeetingStatus.InProgress, ct);

        if (meeting is null) return 0;

        var now = _clock.UtcNow;
        var targets = meeting.Items
            .Where(i => i.Section == CabAgendaSections.ForInformationOnly
                && i.Decision == CabItemDecision.Pending
                && i.ChangeRequest is { DiscussionRequested: false })
            .ToList();

        foreach (var item in targets)
        {
            item.Decision = CabItemDecision.Approved;
            item.DecidedAtUtc = now;
            if (item.ChangeRequest is not null)
            {
                item.ChangeRequest.Status = ChangeStatus.Approved;
                item.ChangeRequest.UpdatedAtUtc = now;
                _auditWriter.Record(db, AuditEventType.Approved, nameof(ChangeRequest), item.ChangeRequest.Id,
                    actor, "Approved en bloc in For Information Only section",
                    changeRequestId: item.ChangeRequest.Id, cabMeetingId: meeting.Id);
            }
        }

        await db.SaveChangesAsync(ct);
        _syncService.Publish(new MeetingSyncEvent(meeting.Id, "BulkApproved", meeting.CurrentItemId));
        return targets.Count;
    }

    public async Task ToggleDiscussionLiveAsync(
        Guid meetingId,
        Guid changeId,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.TeamMember)
        {
            return;
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var change = await db.ChangeRequests.FirstOrDefaultAsync(c => c.Id == changeId, ct);
        if (change is null) return;

        change.DiscussionRequested = !change.DiscussionRequested;
        change.UpdatedAtUtc = _clock.UtcNow;
        _auditWriter.Record(db, AuditEventType.Updated, nameof(ChangeRequest), change.Id, actor,
            change.DiscussionRequested ? "Live discussion flag raised" : "Live discussion flag cleared",
            changeRequestId: change.Id, cabMeetingId: meetingId);

        await db.SaveChangesAsync(ct);
        _syncService.Publish(new MeetingSyncEvent(meetingId, "DiscussionFlagChanged", null));
    }

    public async Task ConfirmTeamNoChangesAsync(Guid meetingId, Guid teamId, CurrentUserInfo actor, CancellationToken ct = default)
    {
        if (actor is null || actor.Role < UserRole.Moderator)
        {
            throw new UnauthorizedAccessException("Moderator or Admin role is required to confirm team attendance.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var attendance = await db.CabMeetingTeamAttendances
            .Include(a => a.Team)
            .FirstOrDefaultAsync(a => a.CabMeetingId == meetingId && a.TeamId == teamId, ct);
        if (attendance is null) return;

        attendance.ConfirmedNoChanges = !attendance.ConfirmedNoChanges;
        attendance.ConfirmedAtUtc = attendance.ConfirmedNoChanges ? _clock.UtcNow : null;
        _auditWriter.Record(
            db,
            AuditEventType.Updated,
            nameof(CabMeetingTeamAttendance),
            attendance.Id,
            actor,
            $"Team '{attendance.Team?.Name ?? teamId.ToString("N")[..8]}' marked {(attendance.ConfirmedNoChanges ? "Confirmed: No Changes" : "unconfirmed")}",
            cabMeetingId: meetingId);
        await db.SaveChangesAsync(ct);
        _syncService.Publish(new MeetingSyncEvent(meetingId, "AttendanceUpdated", null));
    }

    public async Task ToggleChecklistItemAsync(
        Guid meetingId,
        Guid itemId,
        string label,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor is null || actor.Role < UserRole.Moderator)
        {
            throw new UnauthorizedAccessException("Moderator or Admin role is required to update meeting checklists.");
        }

        if (string.IsNullOrWhiteSpace(label)) return;

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var item = await db.CabMeetingItems
            .FirstOrDefaultAsync(i => i.Id == itemId && i.CabMeetingId == meetingId, ct);
        if (item is null) return;

        var checkedList = DeserializeChecklist(item.CheckedChecklistItemsJson).ToList();
        var cleanLabel = label.Trim();
        var existingIdx = checkedList.FindIndex(x => string.Equals(x, cleanLabel, StringComparison.OrdinalIgnoreCase));
        var isChecked = false;
        if (existingIdx >= 0)
        {
            checkedList.RemoveAt(existingIdx);
        }
        else
        {
            checkedList.Add(cleanLabel);
            isChecked = true;
        }

        item.CheckedChecklistItemsJson = JsonSerializer.Serialize(checkedList);
        _auditWriter.Record(
            db,
            AuditEventType.Updated,
            nameof(ChangeRequest),
            item.ChangeRequestId,
            actor,
            $"Checklist item '{cleanLabel}' {(isChecked ? "checked" : "unchecked")} in CAB meeting",
            changeRequestId: item.ChangeRequestId,
            cabMeetingId: meetingId);
        await db.SaveChangesAsync(ct);
        _syncService.Publish(new MeetingSyncEvent(meetingId, "ChecklistUpdated", itemId));
    }

    public async Task<(bool Success, ChangeCommentDto? Comment, string? Error)> AddMeetingCommentAsync(
        Guid meetingId,
        Guid changeRequestId,
        string body,
        CurrentUserInfo actor,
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
        var exists = await db.ChangeRequests.AnyAsync(c => c.Id == changeRequestId, ct);
        if (!exists)
        {
            return (false, null, "Change not found.");
        }

        var now = _clock.UtcNow;
        var cleanBody = body.Trim();
        var comment = new ChangeComment
        {
            Id = Guid.NewGuid(),
            ChangeRequestId = changeRequestId,
            AuthorUserId = actor.UserId,
            AuthorDisplayName = actor.DisplayName,
            AuthorTeamName = actor.TeamName,
            Body = cleanBody,
            CreatedAtUtc = now,
            CabMeetingId = meetingId
        };

        db.ChangeComments.Add(comment);
        var preview = cleanBody.Length > 120 ? cleanBody[..117] + "..." : cleanBody;
        _auditWriter.Record(
            db,
            AuditEventType.CommentAdded,
            nameof(ChangeRequest),
            changeRequestId,
            actor,
            $"Comment added: {preview}",
            changeRequestId: changeRequestId,
            cabMeetingId: meetingId);

        await db.SaveChangesAsync(ct);
        _syncService.Publish(new MeetingSyncEvent(meetingId, "CommentAdded", null));

        return (true, new ChangeCommentDto(
            comment.Id,
            comment.ChangeRequestId,
            comment.AuthorUserId,
            comment.AuthorDisplayName,
            comment.AuthorTeamName,
            comment.Body,
            comment.CreatedAtUtc,
            comment.CabMeetingId), null);
    }

    public void NotifyMeetingChangeUpdated(Guid meetingId)
        => _syncService.Publish(new MeetingSyncEvent(meetingId, "ChangeUpdated", null));

    public async Task<CabMeetingDetailDto?> CloseMeetingAsync(
        Guid meetingId,
        string notes,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.Moderator)
        {
            throw new UnauthorizedAccessException("Moderator or Admin role is required to close a CAB meeting.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var meeting = await db.CabMeetings
            .Include(m => m.Items).ThenInclude(i => i.ChangeRequest!).ThenInclude(c => c.AffectedSystems).ThenInclude(s => s.ManagedSystem!).ThenInclude(ms => ms.ChecklistItems)
            .Include(m => m.Items).ThenInclude(i => i.ChangeRequest!).ThenInclude(c => c.SubmittingTeam)
            .Include(m => m.Items).ThenInclude(i => i.ChangeRequest!).ThenInclude(c => c.Comments)
            .Include(m => m.TeamAttendances).ThenInclude(a => a.Team)
            .FirstOrDefaultAsync(m => m.Id == meetingId, ct);

        if (meeting is null) return null;

        var now = _clock.UtcNow;
        meeting.Status = CabMeetingStatus.Closed;
        meeting.ClosedAtUtc = now;
        meeting.Notes = notes.Trim();

        var (md, plain) = BuildSummarySnapshots(meeting);
        meeting.SummaryMarkdownSnapshot = md;
        meeting.SummaryPlainTextSnapshot = plain;

        _auditWriter.Record(
            db,
            AuditEventType.MeetingClosed,
            nameof(CabMeetingEntity),
            meeting.Id,
            actor,
            $"CAB meeting closed ({meeting.Items.Count(i => i.Decision == CabItemDecision.Approved)} approved)",
            cabMeetingId: meeting.Id);

        await db.SaveChangesAsync(ct);
        _syncService.Publish(new MeetingSyncEvent(meeting.Id, "MeetingClosed", null));
        return await GetMeetingByIdAsync(meeting.Id, ct);
    }

    private async Task<(List<ChangeRequest> Entities, IReadOnlyList<OrderedAgendaEntry> Entries)> BuildAgendaCandidatesAsync(
        IAppDbContext db,
        DateTime now,
        bool groupByTeam,
        bool includeFullDetails,
        CancellationToken ct)
    {
        IQueryable<ChangeRequest> query = db.ChangeRequests;
        if (includeFullDetails)
        {
            query = query
                .AsNoTracking()
                .Include(c => c.SubmittingTeam)
                .Include(c => c.CreatedByUser)
                .Include(c => c.ReferenceLinks)
                .Include(c => c.AffectedSystems).ThenInclude(s => s.ManagedSystem)
                .Include(c => c.AffectedSites).ThenInclude(s => s.Site);
        }
        else
        {
            query = query
                .Include(c => c.SubmittingTeam)
                .Include(c => c.AffectedSystems)
                .Include(c => c.AffectedSites);
        }

        var candidateEntities = await query
            .Where(c => c.Status == ChangeStatus.Scheduled
                || c.Status == ChangeStatus.InReview
                || c.Status == ChangeStatus.NeedsClarification
                || c.NeedsPostReview
                || (c.Status == ChangeStatus.Approved && c.PlannedEndUtc.HasValue && c.PlannedEndUtc.Value < now))
            .ToListAsync(ct);

        var freezes = await db.FreezeWindows.AsNoTracking()
            .Include(f => f.TargetSites)
            .Include(f => f.TargetSystems)
            .Where(f => f.IsActive && f.Severity == FreezeSeverity.HardFreeze)
            .ToListAsync(ct);

        var candidates = candidateEntities.Select(c =>
        {
            var hasHardFreeze = c.PlannedStartUtc.HasValue && c.PlannedEndUtc.HasValue && freezes.Any(f =>
                ConflictDetector.WindowsOverlap(c.PlannedStartUtc.Value, c.PlannedEndUtc.Value, f.StartUtc, f.EndUtc)
                && (f.AppliesToAllSystems
                    || f.TargetSystems.Any(ts => c.AffectedSystems.Any(cs => cs.ManagedSystemId == ts.ManagedSystemId))
                    || f.TargetSites.Any(ts => c.AffectedSites.Any(asite => asite.SiteId == ts.SiteId))));

            return new AgendaCandidate(
                c.Id,
                c.SubmittingTeam?.Name ?? string.Empty,
                c.Category,
                c.Status,
                c.PlannedStartUtc,
                c.PlannedEndUtc,
                c.ImpactLevel,
                c.RiskLevel,
                c.NeedsPostReview,
                c.DiscussionRequested,
                hasHardFreeze);
        }).ToList();

        var orderedAgenda = _agendaBuilder.Build(candidates, now, groupByTeam);
        return (candidateEntities, orderedAgenda);
    }

    private (string Markdown, string PlainText) BuildSummarySnapshots(CabMeetingEntity meeting)
    {
        var md = new StringBuilder();
        var plain = new StringBuilder();

        md.AppendLine($"# CAB Meeting Summary ({meeting.StartedAtUtc ?? meeting.ScheduledAtUtc:yyyy-MM-dd HH:mm} UTC)");
        plain.AppendLine($"CAB MEETING SUMMARY ({meeting.StartedAtUtc ?? meeting.ScheduledAtUtc:yyyy-MM-dd HH:mm} UTC)");
        plain.AppendLine();

        if (!string.IsNullOrWhiteSpace(meeting.Notes))
        {
            md.AppendLine().AppendLine($"> {meeting.Notes}");
            plain.AppendLine($"Notes: {meeting.Notes}").AppendLine();
        }

        void AppendGroup(string heading, IEnumerable<CabMeetingItem> groupItems)
        {
            var list = groupItems.ToList();
            md.AppendLine().AppendLine($"## {heading} ({list.Count})");
            plain.AppendLine($"{heading.ToUpperInvariant()} ({list.Count})");
            if (list.Count == 0)
            {
                md.AppendLine("- None");
                plain.AppendLine("  - None");
                return;
            }

            foreach (var item in list)
            {
                var c = item.ChangeRequest;
                var sys = c?.AffectedSystems.Count > 0
                    ? string.Join(", ", c.AffectedSystems.Select(s => s.ManagedSystem?.Code).Where(x => !string.IsNullOrWhiteSpace(x)))
                    : "-";
                var team = c?.SubmittingTeam?.ShortCode ?? "-";
                var window = ChangeDateFormatter.FormatWindow(
                    c?.PlannedStartUtc,
                    c?.PlannedEndUtc,
                    _schedulingOptions.DateMode);
                var checklist = c is null ? [] : BuildDeduplicatedChecklist(c);
                var checkedSet = DeserializeChecklist(item.CheckedChecklistItemsJson).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var checkedCount = checklist.Count(ci => checkedSet.Contains(ci));
                var checklistPart = checklist.Count > 0 ? $" [Checklist: {checkedCount}/{checklist.Count}]" : string.Empty;
                var extra = string.IsNullOrWhiteSpace(item.ConditionsCsv) ? string.Empty : $" [Conditions: {item.ConditionsCsv}]";
                var clar = string.IsNullOrWhiteSpace(item.ClarificationTeamsCsv) ? string.Empty : $" [Teams: {item.ClarificationTeamsCsv}]";
                var line = $"[{sys}] {c?.Title} ({team}, {window}){checklistPart}{extra}{clar}";
                md.AppendLine($"- {line}");
                plain.AppendLine($"  - {line}");

                var meetingComments = c?.Comments
                    .Where(cm => cm.CabMeetingId == meeting.Id)
                    .OrderBy(cm => cm.CreatedAtUtc)
                    .ToList() ?? [];
                foreach (var cm in meetingComments)
                {
                    var commentLine = $"{cm.AuthorDisplayName}: {cm.Body}";
                    md.AppendLine($"  - {commentLine}");
                    plain.AppendLine($"    - {commentLine}");
                }
            }
            plain.AppendLine();
        }

        var approved = meeting.Items.Where(i => i.Decision == CabItemDecision.Approved);
        var downtimes = approved.Where(i => i.ChangeRequest is { ImpactLevel: not ImpactLevel.None });
        var clarifications = meeting.Items.Where(i => i.Decision == CabItemDecision.NeedsClarification);
        var deferred = meeting.Items.Where(i => i.Decision is CabItemDecision.Deferred or CabItemDecision.Rejected);

        AppendGroup("Approved Changes", approved);
        AppendGroup("Scheduled Downtimes & Interruptions", downtimes);
        AppendGroup("Clarification Requested", clarifications);
        AppendGroup("Deferred / Not Approved", deferred);

        return (md.ToString(), plain.ToString());
    }

    private static IReadOnlyList<string> BuildDeduplicatedChecklist(ChangeRequest change)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();

        var orderedSystems = change.AffectedSystems
            .Where(s => s.ManagedSystem is not null)
            .OrderBy(s => s.ManagedSystem!.Code);

        foreach (var sysRef in orderedSystems)
        {
            foreach (var item in sysRef.ManagedSystem!.ChecklistItems.OrderBy(ci => ci.SortOrder).ThenBy(ci => ci.Label))
            {
                var clean = item.Label?.Trim();
                if (!string.IsNullOrWhiteSpace(clean) && seen.Add(clean))
                {
                    result.Add(clean);
                }
            }
        }

        return result;
    }

    private static IReadOnlyList<string> DeserializeChecklist(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static IReadOnlyList<string> SplitCsv(string csv)
        => string.IsNullOrWhiteSpace(csv)
            ? []
            : csv.Split(['|', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

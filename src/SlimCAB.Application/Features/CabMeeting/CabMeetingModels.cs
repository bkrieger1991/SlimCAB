using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Application.Features.CabMeeting;

public sealed record CabMeetingItemDto(
    Guid Id,
    Guid ChangeRequestId,
    int SortOrder,
    string Section,
    CabItemDecision Decision,
    IReadOnlyList<string> Conditions,
    string ModeratorNotes,
    IReadOnlyList<string> ClarificationTeams,
    ChangeListItemDto Change,
    IReadOnlyList<string> ChecklistItems,
    IReadOnlyList<string> CheckedChecklistItems,
    IReadOnlyList<ChangeCommentDto> Comments);

public sealed record TeamAttendanceDto(
    Guid TeamId,
    string TeamName,
    string ShortCode,
    string ColorHex,
    int TotalItems,
    int PendingItems,
    bool ConfirmedNoChanges);

public sealed record CabMeetingDetailDto(
    Guid Id,
    DateTime ScheduledAtUtc,
    DateTime? StartedAtUtc,
    DateTime? ClosedAtUtc,
    CabMeetingStatus Status,
    Guid? CurrentItemId,
    int TimeboxSecondsPerItem,
    string Notes,
    string SummaryMarkdownSnapshot,
    string SummaryPlainTextSnapshot,
    IReadOnlyList<CabMeetingItemDto> Items,
    IReadOnlyList<TeamAttendanceDto> TeamAttendances);

public sealed record CabMeetingSummaryDto(
    Guid Id,
    DateTime ScheduledAtUtc,
    DateTime? ClosedAtUtc,
    CabMeetingStatus Status,
    int ItemCount,
    int ApprovedCount);

public sealed record CabAgendaPreviewItemDto(
    string Section,
    ChangeListItemDto Change);

public sealed record CabMeetingPreviewDto(
    int TotalItems,
    int PendingOutcomesCount,
    int EmergencyReviewsCount,
    int ScheduledNormalCount,
    int StandardInfoCount,
    int TbdDateCount,
    IReadOnlyList<CabAgendaPreviewItemDto> Items);

public sealed record RecordCabDecisionRequest(
    Guid MeetingId,
    Guid ItemId,
    CabItemDecision Decision,
    IReadOnlyList<string> Conditions,
    string ModeratorNotes,
    IReadOnlyList<string> ClarificationTeams);

public sealed record RecordCabDecisionResult(
    bool Success,
    Guid? NextItemId,
    string? Error = null);

public sealed record MeetingSyncEvent(
    Guid MeetingId,
    string EventKind,
    Guid? CurrentItemId);

/// <summary>
/// Broadcasts live CAB meeting updates across active InteractiveServer browser sessions.
/// </summary>
public interface IMeetingSyncService
{
    event Action<MeetingSyncEvent>? OnMeetingChanged;
    void Publish(MeetingSyncEvent syncEvent);
}

using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;

namespace SlimCAB.Application.Features.Changes;

public sealed record ReferenceLinkDto(string Url, string Label);

public sealed record AffectedSystemRefDto(
    Guid Id,
    string Code,
    string Name,
    SystemCriticality Criticality);

public sealed record ChangeListItemDto(
    Guid Id,
    string Title,
    string Summary,
    Guid? SubmittingTeamId,
    string SubmittingTeamName,
    string SubmittingTeamShortCode,
    string SubmittingTeamColor,
    IReadOnlyList<AffectedSystemRefDto> AffectedSystems,
    ChangeCategory Category,
    ChangeStatus Status,
    DateTime? PlannedStartUtc,
    DateTime? PlannedEndUtc,
    DateTime? ActualCompletedAtUtc,
    ImpactLevel ImpactLevel,
    int DowntimeMinutes,
    RiskLevel RiskLevel,
    TestStatus TestStatus,
    RollbackCapability RollbackCapability,
    string RollbackNotes,
    bool DiscussionRequested,
    bool NeedsPostReview,
    bool CausedIncident,
    string CreatedByDisplayName,
    DateTime CreatedAtUtc,
    IReadOnlyList<ReferenceLinkDto> ReferenceLinks,
    IReadOnlyList<string> AffectedSiteNames,
    Guid CreatedByUserId = default,
    Guid? ExternalIntegrationId = null,
    string ExternalDisplayKey = "",
    string ExternalStatus = "")
{
    public bool IsUnassigned => !SubmittingTeamId.HasValue;

    public string SystemCodesDisplay => AffectedSystems.Count == 0
        ? "-"
        : string.Join(", ", AffectedSystems.Select(s => s.Code));

    public SystemCriticality HighestCriticality => AffectedSystems.Count == 0
        ? SystemCriticality.Medium
        : AffectedSystems.Max(s => s.Criticality);
}

public sealed record AuditEventDto(
    Guid Id,
    DateTime OccurredAtUtc,
    string ActorDisplayName,
    string ActorTeamName,
    AuditEventType EventType,
    string Summary,
    string DetailsJson);

public sealed record ChangeCommentDto(
    Guid Id,
    Guid ChangeRequestId,
    Guid AuthorUserId,
    string AuthorDisplayName,
    string AuthorTeamName,
    string Body,
    DateTime CreatedAtUtc,
    Guid? CabMeetingId);

public sealed record ChangeDetailDto(
    ChangeListItemDto Change,
    string StakeholdersToNotify,
    string FreezeExceptionReason,
    string IncidentReferenceUrl,
    string IncidentNotes,
    IReadOnlyList<Guid> AffectedSiteIds,
    IReadOnlyList<AuditEventDto> AuditHistory,
    IReadOnlyList<DetectedConflict> CurrentConflicts,
    IReadOnlyList<ChangeCommentDto> Comments);

public sealed record SaveChangeRequest(
    Guid? Id,
    string Title,
    string Summary,
    Guid SubmittingTeamId,
    IReadOnlyList<Guid> AffectedSystemIds,
    IReadOnlyList<Guid> AffectedSiteIds,
    ChangeCategory Category,
    bool SaveAsDraft,
    DateTime? PlannedStartUtc,
    DateTime? PlannedEndUtc,
    ImpactLevel ImpactLevel,
    int DowntimeMinutes,
    RiskLevel RiskLevel,
    TestStatus TestStatus,
    RollbackCapability RollbackCapability,
    string RollbackNotes,
    string StakeholdersToNotify,
    string FreezeExceptionReason,
    IReadOnlyList<ReferenceLinkDto> ReferenceLinks);

public sealed record SaveChangeResult(
    bool Success,
    Guid? ChangeId,
    IReadOnlyList<string> Errors,
    IReadOnlyList<DetectedConflict> Conflicts);

public sealed record SubmitOutcomeRequest(
    Guid ChangeId,
    ChangeStatus Outcome,
    string? Reason,
    DateTime? NewPlannedStartUtc,
    DateTime? NewPlannedEndUtc);

public sealed record ChangeFilterQuery(
    Guid? TeamId = null,
    Guid? SystemId = null,
    Guid? SiteId = null,
    ChangeCategory? Category = null,
    ChangeStatus? Status = null,
    string? SearchText = null,
    bool IncludeCompleted = false);

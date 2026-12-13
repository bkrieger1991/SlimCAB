using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;

namespace SlimCAB.Application.Features.Changes;

public sealed record ReferenceLinkDto(string Url, string Label);

public sealed record ChangeListItemDto(
    Guid Id,
    string Title,
    string Summary,
    Guid SubmittingTeamId,
    string SubmittingTeamName,
    string SubmittingTeamShortCode,
    string SubmittingTeamColor,
    Guid PrimarySystemId,
    string PrimarySystemCode,
    string PrimarySystemName,
    SystemCriticality PrimarySystemCriticality,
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
    IReadOnlyList<string> AffectedSiteNames);

public sealed record AuditEventDto(
    Guid Id,
    DateTime OccurredAtUtc,
    string ActorDisplayName,
    string ActorTeamName,
    AuditEventType EventType,
    string Summary,
    string DetailsJson);

public sealed record ChangeDetailDto(
    ChangeListItemDto Change,
    string StakeholdersToNotify,
    string FreezeExceptionReason,
    string IncidentReferenceUrl,
    string IncidentNotes,
    IReadOnlyList<Guid> SecondarySystemIds,
    IReadOnlyList<string> SecondarySystemCodes,
    IReadOnlyList<Guid> AffectedSiteIds,
    IReadOnlyList<AuditEventDto> AuditHistory,
    IReadOnlyList<DetectedConflict> CurrentConflicts);

public sealed record SaveChangeRequest(
    Guid? Id,
    string Title,
    string Summary,
    Guid SubmittingTeamId,
    Guid PrimarySystemId,
    IReadOnlyList<Guid> SecondarySystemIds,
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

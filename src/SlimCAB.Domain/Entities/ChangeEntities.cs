using SlimCAB.Domain.Enums;

namespace SlimCAB.Domain.Entities;

/// <summary>
/// Core domain entity representing a planned, in-review, or completed IT change.
/// </summary>
public class ChangeRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;

    public Guid? SubmittingTeamId { get; set; }
    public Team? SubmittingTeam { get; set; }

    public ChangeCategory Category { get; set; } = ChangeCategory.Normal;
    public ChangeStatus Status { get; set; } = ChangeStatus.Draft;

    public DateTime? PlannedStartUtc { get; set; }
    public DateTime? PlannedEndUtc { get; set; }
    public DateTime? ActualCompletedAtUtc { get; set; }

    public ImpactLevel ImpactLevel { get; set; } = ImpactLevel.None;
    public int DowntimeMinutes { get; set; }
    public RiskLevel RiskLevel { get; set; } = RiskLevel.Low;
    public TestStatus TestStatus { get; set; } = TestStatus.TestedOnStaging;
    public RollbackCapability RollbackCapability { get; set; } = RollbackCapability.AutomatedOrSimple;
    public string RollbackNotes { get; set; } = string.Empty;
    public string StakeholdersToNotify { get; set; } = string.Empty;
    public string FreezeExceptionReason { get; set; } = string.Empty;

    public bool DiscussionRequested { get; set; }
    public bool NeedsPostReview { get; set; }
    public bool CausedIncident { get; set; }
    public string IncidentReferenceUrl { get; set; } = string.Empty;
    public string IncidentNotes { get; set; } = string.Empty;

    public Guid? TemplateId { get; set; }
    public DateTime? SeriesOccurrenceDateUtc { get; set; }

    public Guid? ExternalIntegrationId { get; set; }
    public ExternalIntegration? ExternalIntegration { get; set; }
    public Guid? InboundApiKeyId { get; set; }
    public InboundApiKey? InboundApiKey { get; set; }
    public string? ExternalItemId { get; set; }
    public string ExternalDisplayKey { get; set; } = string.Empty;
    public string ExternalStatus { get; set; } = string.Empty;

    public Guid CreatedByUserId { get; set; }
    public AppUser? CreatedByUser { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAtUtc { get; set; } = DateTime.UtcNow;

    public ICollection<ChangeAffectedSystem> AffectedSystems { get; set; } = new List<ChangeAffectedSystem>();
    public ICollection<ChangeAffectedSite> AffectedSites { get; set; } = new List<ChangeAffectedSite>();
    public ICollection<ChangeReferenceLink> ReferenceLinks { get; set; } = new List<ChangeReferenceLink>();
    public ICollection<ChangeComment> Comments { get; set; } = new List<ChangeComment>();
    public ICollection<AuditEvent> AuditEvents { get; set; } = new List<AuditEvent>();
}

/// <summary>
/// Managed system impacted by a change request.
/// </summary>
public class ChangeAffectedSystem
{
    public Guid ChangeRequestId { get; set; }
    public ChangeRequest? ChangeRequest { get; set; }
    public Guid ManagedSystemId { get; set; }
    public ManagedSystem? ManagedSystem { get; set; }
}

/// <summary>
/// Site impacted by a change request.
/// </summary>
public class ChangeAffectedSite
{
    public Guid ChangeRequestId { get; set; }
    public ChangeRequest? ChangeRequest { get; set; }
    public Guid SiteId { get; set; }
    public Site? Site { get; set; }
}

/// <summary>
/// External URL reference pasted by a team (issue, pull request, or documentation).
/// </summary>
public class ChangeReferenceLink
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ChangeRequestId { get; set; }
    public ChangeRequest? ChangeRequest { get; set; }
    public string Url { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
}

/// <summary>
/// Persistent comment recorded on a change request during review, clarification, or preparation.
/// </summary>
public class ChangeComment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ChangeRequestId { get; set; }
    public ChangeRequest? ChangeRequest { get; set; }
    public Guid AuthorUserId { get; set; }
    public string AuthorDisplayName { get; set; } = string.Empty;
    public string AuthorTeamName { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid? CabMeetingId { get; set; }
}

/// <summary>
/// Recurring change template used to generate scheduled draft occurrences for release trains.
/// </summary>
public class ChangeTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public Guid TeamId { get; set; }
    public Team? Team { get; set; }

    public ChangeCategory DefaultCategory { get; set; } = ChangeCategory.Standard;
    public ImpactLevel DefaultImpactLevel { get; set; } = ImpactLevel.None;
    public int DefaultDowntimeMinutes { get; set; }
    public RiskLevel DefaultRiskLevel { get; set; } = RiskLevel.Low;
    public string DefaultTitle { get; set; } = string.Empty;
    public string DefaultSummary { get; set; } = string.Empty;
    public string DefaultRollbackNotes { get; set; } = string.Empty;

    public RecurrencePattern RecurrencePattern { get; set; } = RecurrencePattern.Weekly;
    public DayOfWeek DayOfWeek { get; set; } = DayOfWeek.Thursday;
    public int StartHourUtc { get; set; } = 17;
    public int StartMinuteUtc { get; set; }
    public int DurationMinutes { get; set; } = 30;
    public DateTime AnchorDateUtc { get; set; } = DateTime.UtcNow.Date;
    public string SkippedDatesCsv { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;

    public ICollection<ChangeTemplateAffectedSystem> AffectedSystems { get; set; } = new List<ChangeTemplateAffectedSystem>();
}

/// <summary>
/// Managed system targeted by a recurring change template.
/// </summary>
public class ChangeTemplateAffectedSystem
{
    public Guid ChangeTemplateId { get; set; }
    public ChangeTemplate? ChangeTemplate { get; set; }
    public Guid ManagedSystemId { get; set; }
    public ManagedSystem? ManagedSystem { get; set; }
}

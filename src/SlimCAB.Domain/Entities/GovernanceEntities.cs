using SlimCAB.Domain.Enums;

namespace SlimCAB.Domain.Entities;

/// <summary>
/// Represents a Change Advisory Board (CAB) meeting session and its persisted minutes.
/// </summary>
public class CabMeeting
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime ScheduledAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? ClosedAtUtc { get; set; }
    public CabMeetingStatus Status { get; set; } = CabMeetingStatus.Scheduled;
    public Guid? CurrentItemId { get; set; }
    public int TimeboxSecondsPerItem { get; set; } = 90;
    public string Notes { get; set; } = string.Empty;
    public string SummaryMarkdownSnapshot { get; set; } = string.Empty;
    public string SummaryPlainTextSnapshot { get; set; } = string.Empty;

    public Guid? StartedByUserId { get; set; }
    public ICollection<CabMeetingItem> Items { get; set; } = new List<CabMeetingItem>();
    public ICollection<CabMeetingTeamAttendance> TeamAttendances { get; set; } = new List<CabMeetingTeamAttendance>();
}

/// <summary>
/// Agenda entry linking a change request to a CAB meeting and recording the decision.
/// </summary>
public class CabMeetingItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CabMeetingId { get; set; }
    public CabMeeting? CabMeeting { get; set; }
    public Guid ChangeRequestId { get; set; }
    public ChangeRequest? ChangeRequest { get; set; }
    public int SortOrder { get; set; }
    public string Section { get; set; } = string.Empty;
    public CabItemDecision Decision { get; set; } = CabItemDecision.Pending;
    public string ConditionsCsv { get; set; } = string.Empty;
    public string ModeratorNotes { get; set; } = string.Empty;
    public string ClarificationTeamsCsv { get; set; } = string.Empty;
    public string CheckedChecklistItemsJson { get; set; } = "[]";
    public DateTime? DecidedAtUtc { get; set; }
}

/// <summary>
/// Tracks team confirmation during a CAB meeting, including teams with zero changes.
/// </summary>
public class CabMeetingTeamAttendance
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CabMeetingId { get; set; }
    public CabMeeting? CabMeeting { get; set; }
    public Guid TeamId { get; set; }
    public Team? Team { get; set; }
    public bool ConfirmedNoChanges { get; set; }
    public DateTime? ConfirmedAtUtc { get; set; }
}

/// <summary>
/// Configured blackout or freeze window restricting or warning against changes.
/// </summary>
public class FreezeWindow
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public FreezeSeverity Severity { get; set; } = FreezeSeverity.SoftWarning;
    public bool AppliesToAllSystems { get; set; } = true;
    public bool IsActive { get; set; } = true;

    public ICollection<FreezeWindowSite> TargetSites { get; set; } = new List<FreezeWindowSite>();
    public ICollection<FreezeWindowSystem> TargetSystems { get; set; } = new List<FreezeWindowSystem>();
}

/// <summary>
/// Site scope for a freeze window when not globally applied.
/// </summary>
public class FreezeWindowSite
{
    public Guid FreezeWindowId { get; set; }
    public FreezeWindow? FreezeWindow { get; set; }
    public Guid SiteId { get; set; }
    public Site? Site { get; set; }
}

/// <summary>
/// Specific system scope for a freeze window when not globally applied.
/// </summary>
public class FreezeWindowSystem
{
    public Guid FreezeWindowId { get; set; }
    public FreezeWindow? FreezeWindow { get; set; }
    public Guid ManagedSystemId { get; set; }
    public ManagedSystem? ManagedSystem { get; set; }
}

/// <summary>
/// Append-only audit log entry capturing all governance-relevant actions.
/// </summary>
public class AuditEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ChangeRequestId { get; set; }
    public ChangeRequest? ChangeRequest { get; set; }
    public string EntityType { get; set; } = string.Empty;
    public Guid EntityId { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
    public Guid ActorUserId { get; set; }
    public string ActorDisplayName { get; set; } = string.Empty;
    public string ActorTeamName { get; set; } = string.Empty;
    public AuditEventType EventType { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string DetailsJson { get; set; } = string.Empty;
    public Guid? CabMeetingId { get; set; }
}

/// <summary>
/// Application user provisioned either locally or via generic OpenID Connect login.
/// </summary>
public class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ExternalSubject { get; set; } = string.Empty;
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public UserRole Role { get; set; } = UserRole.TeamMember;
    public Guid? TeamId { get; set; }
    public Team? Team { get; set; }
    public bool IsLocalAccount { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public bool MustChangePassword { get; set; }
    public int FailedLoginAttempts { get; set; }
    public DateTime? LockoutEndUtc { get; set; }
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Reusable quick-insert text snippet maintained by administrators for change and CAB comments.
/// </summary>
public class CommentSnippet
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Label { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}

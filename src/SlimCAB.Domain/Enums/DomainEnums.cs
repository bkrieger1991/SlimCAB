namespace SlimCAB.Domain.Enums;

/// <summary>
/// Categorizes a change by governance and CAB review requirements.
/// </summary>
public enum ChangeCategory
{
    Standard = 0,
    Normal = 1,
    Emergency = 2
}

/// <summary>
/// Represents the lifecycle state of a change request.
/// </summary>
public enum ChangeStatus
{
    Draft = 0,
    Scheduled = 1,
    InReview = 2,
    NeedsClarification = 3,
    Approved = 4,
    Completed = 5,
    RolledBack = 6,
    Deferred = 7,
    Canceled = 8
}

/// <summary>
/// Expected operational impact or service interruption during execution.
/// </summary>
public enum ImpactLevel
{
    None = 0,
    BriefInterruption = 1,
    MaintenanceWindow = 2
}

/// <summary>
/// Assessed technical and operational risk level of a change.
/// </summary>
public enum RiskLevel
{
    Low = 0,
    Medium = 1,
    High = 2
}

/// <summary>
/// Verification state prior to production rollout.
/// </summary>
public enum TestStatus
{
    NotApplicable = 0,
    TestedOnStaging = 1,
    VerifiedInProductionLike = 2,
    Untested = 3
}

/// <summary>
/// Availability and complexity of reverting the change if issues occur.
/// </summary>
public enum RollbackCapability
{
    AutomatedOrSimple = 0,
    ManualStepsRequired = 1,
    NoDirectRollback = 2
}

/// <summary>
/// Business criticality classification for a managed system.
/// </summary>
public enum SystemCriticality
{
    Low = 0,
    Medium = 1,
    High = 2,
    Critical = 3
}

/// <summary>
/// Directed dependency relationship between two managed systems.
/// </summary>
public enum DependencyType
{
    DependsOn = 0,
    Impacts = 1
}

/// <summary>
/// Matching strategy for local URL pattern recognition rules.
/// </summary>
public enum UrlPatternType
{
    Prefix = 0,
    Regex = 1
}

/// <summary>
/// Enforcement level of a change freeze window.
/// </summary>
public enum FreezeSeverity
{
    SoftWarning = 0,
    HardFreeze = 1
}

/// <summary>
/// Lifecycle status of a CAB meeting session.
/// </summary>
public enum CabMeetingStatus
{
    Scheduled = 0,
    InProgress = 1,
    Closed = 2
}

/// <summary>
/// Decision recorded for a change during a CAB meeting.
/// </summary>
public enum CabItemDecision
{
    Pending = 0,
    Approved = 1,
    NeedsClarification = 2,
    Deferred = 3,
    Rejected = 4
}

/// <summary>
/// Application-wide authorization role.
/// </summary>
public enum UserRole
{
    Viewer = 0,
    TeamMember = 1,
    Moderator = 2,
    Admin = 3
}

/// <summary>
/// Immutable audit trail event classification.
/// </summary>
public enum AuditEventType
{
    Created = 0,
    Updated = 1,
    StatusChanged = 2,
    Approved = 3,
    ConditionAdded = 4,
    NeedsClarification = 5,
    Deferred = 6,
    Completed = 7,
    RolledBack = 8,
    Canceled = 9,
    FreezeExceptionRequested = 10,
    FreezeExceptionApproved = 11,
    FlaggedAsIncidentCause = 12,
    MeetingStarted = 13,
    MeetingClosed = 14,
    LoginSucceeded = 15,
    LoginFailed = 16,
    AccountLockedOut = 17,
    Logout = 18,
    PasswordChanged = 19,
    UserCreated = 20,
    UserUpdated = 21,
    RoleChanged = 22,
    ReportExported = 23,
    CatalogUpdated = 24,
    FreezeWindowUpdated = 25,
    CommentAdded = 26,
    IntegrationUpdated = 27,
    ExternalChangeImported = 28,
    AccountLockedByAdmin = 29,
    AccountUnlockedByAdmin = 30,
    UserAnonymized = 31,
    AuthLogsPurged = 32,
    SessionsRevoked = 33
}

/// <summary>
/// Recurrence cadence for recurring change series templates.
/// </summary>
public enum RecurrencePattern
{
    Weekly = 0,
    BiWeekly = 1,
    Monthly = 2
}

/// <summary>
/// Supported external change discovery source providers.
/// </summary>
public enum ExternalProviderType
{
    GitHub = 0,
    AzureDevOps = 1,
    Jira = 2,
    Bitbucket = 3,
    GitLab = 4,
    YouTrack = 5,
    OpenProject = 6
}

/// <summary>
/// Authentication scheme used against an external provider REST API.
/// </summary>
public enum ExternalAuthMode
{
    BearerToken = 0,
    BasicCredentials = 1
}

/// <summary>
/// Target status assigned to newly discovered external changes.
/// </summary>
public enum IntegrationImportMode
{
    Draft = 0,
    ScheduledTbd = 1
}

/// <summary>
/// Result classification of the most recent synchronization attempt for an integration.
/// </summary>
public enum IntegrationSyncOutcome
{
    NeverRun = 0,
    Succeeded = 1,
    PartialWarning = 2,
    Failed = 3,
    AutoPausedAuthError = 4
}

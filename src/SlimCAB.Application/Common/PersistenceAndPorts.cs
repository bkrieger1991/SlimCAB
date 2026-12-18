using Microsoft.EntityFrameworkCore;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Application.Common;

/// <summary>
/// Persistence abstraction exposing entity sets for application-layer queries and commands.
/// </summary>
public interface IAppDbContext : IAsyncDisposable, IDisposable
{
    DbSet<Team> Teams { get; }
    DbSet<Site> Sites { get; }
    DbSet<ManagedSystem> ManagedSystems { get; }
    DbSet<SystemSite> SystemSites { get; }
    DbSet<SystemChecklistItem> SystemChecklistItems { get; }
    DbSet<SystemDependency> SystemDependencies { get; }
    DbSet<UrlMatchRule> UrlMatchRules { get; }
    DbSet<ChangeRequest> ChangeRequests { get; }
    DbSet<ChangeAffectedSystem> ChangeAffectedSystems { get; }
    DbSet<ChangeAffectedSite> ChangeAffectedSites { get; }
    DbSet<ChangeReferenceLink> ChangeReferenceLinks { get; }
    DbSet<ChangeComment> ChangeComments { get; }
    DbSet<ChangeTemplate> ChangeTemplates { get; }
    DbSet<ChangeTemplateAffectedSystem> ChangeTemplateAffectedSystems { get; }
    DbSet<CabMeeting> CabMeetings { get; }
    DbSet<CabMeetingItem> CabMeetingItems { get; }
    DbSet<CabMeetingTeamAttendance> CabMeetingTeamAttendances { get; }
    DbSet<FreezeWindow> FreezeWindows { get; }
    DbSet<FreezeWindowSite> FreezeWindowSites { get; }
    DbSet<FreezeWindowSystem> FreezeWindowSystems { get; }
    DbSet<CommentSnippet> CommentSnippets { get; }
    DbSet<ExternalIntegration> ExternalIntegrations { get; }
    DbSet<InboundApiKey> InboundApiKeys { get; }
    DbSet<AuditEvent> AuditEvents { get; }
    DbSet<AppUser> AppUsers { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Creates short-lived database context instances safe for Blazor InteractiveServer circuits.
/// </summary>
public interface IAppDbContextFactory
{
    Task<IAppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Provides the current UTC timestamp for deterministic testing.
/// </summary>
public interface IDateTimeProvider
{
    DateTime UtcNow { get; }
}

/// <summary>
/// Represents the authenticated user's identity and authorization context.
/// </summary>
public sealed record CurrentUserInfo(
    Guid UserId,
    string Username,
    string DisplayName,
    string Email,
    UserRole Role,
    Guid? TeamId,
    string TeamName,
    bool IsLocalAccount = false)
{
    public bool CanManageAllTeams => Role >= UserRole.Moderator;

    public bool CanCreateOwnTeamItems
        => Role >= UserRole.Moderator || (Role == UserRole.TeamMember && TeamId.HasValue);

    public bool CanManageTeam(Guid teamId)
        => Role >= UserRole.Moderator
           || (Role == UserRole.TeamMember && TeamId.HasValue && TeamId.Value == teamId);

    public bool CanManageOrClaimChange(Guid? submittingTeamId)
        => submittingTeamId.HasValue
            ? CanManageTeam(submittingTeamId.Value)
            : CanCreateOwnTeamItems;
}

/// <summary>
/// Resolves the current user for the active HTTP request or Blazor circuit.
/// </summary>
public interface ICurrentUserAccessor
{
    Task<CurrentUserInfo?> GetCurrentUserAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Appends immutable audit trail events for governance actions.
/// </summary>
public interface IAuditWriter
{
    void Record(
        IAppDbContext db,
        AuditEventType eventType,
        string entityType,
        Guid entityId,
        CurrentUserInfo actor,
        string summary,
        Guid? changeRequestId = null,
        object? details = null,
        Guid? cabMeetingId = null);
}

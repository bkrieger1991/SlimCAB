using SlimCAB.Domain.Enums;

namespace SlimCAB.Domain.Entities;

/// <summary>
/// Organizational team responsible for systems and submitting changes.
/// </summary>
public class Team
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string ShortCode { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#3B82F6";
    public bool IsActive { get; set; } = true;

    public ICollection<AppUser> Members { get; set; } = new List<AppUser>();
    public ICollection<ManagedSystem> OwnedSystems { get; set; } = new List<ManagedSystem>();
}

/// <summary>
/// Physical plant, office, or global location scope.
/// </summary>
public class Site
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public bool IsGlobal { get; set; }
    public bool IsActive { get; set; } = true;

    public ICollection<SystemSite> SystemSites { get; set; } = new List<SystemSite>();
}

/// <summary>
/// Lightweight system catalog entry representing an application, service, or infrastructure component.
/// </summary>
public class ManagedSystem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public Guid OwnerTeamId { get; set; }
    public Team? OwnerTeam { get; set; }
    public SystemCriticality Criticality { get; set; } = SystemCriticality.Medium;
    public bool IsActive { get; set; } = true;

    public ICollection<SystemSite> SystemSites { get; set; } = new List<SystemSite>();
    public ICollection<SystemChecklistItem> ChecklistItems { get; set; } = new List<SystemChecklistItem>();
    public ICollection<UrlMatchRule> UrlMatchRules { get; set; } = new List<UrlMatchRule>();
    public ICollection<SystemDependency> OutgoingDependencies { get; set; } = new List<SystemDependency>();
    public ICollection<SystemDependency> IncomingDependencies { get; set; } = new List<SystemDependency>();
}

/// <summary>
/// Join entity linking a managed system to the sites where it operates.
/// </summary>
public class SystemSite
{
    public Guid ManagedSystemId { get; set; }
    public ManagedSystem? ManagedSystem { get; set; }
    public Guid SiteId { get; set; }
    public Site? Site { get; set; }
}

/// <summary>
/// Directed dependency edge between two managed systems.
/// </summary>
public class SystemDependency
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SourceSystemId { get; set; }
    public ManagedSystem? SourceSystem { get; set; }
    public Guid TargetSystemId { get; set; }
    public ManagedSystem? TargetSystem { get; set; }
    public DependencyType DependencyType { get; set; } = DependencyType.DependsOn;
    public string Notes { get; set; } = string.Empty;
}

/// <summary>
/// Configurable moderation verification checklist item assigned to a managed system.
/// </summary>
public class SystemChecklistItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ManagedSystemId { get; set; }
    public ManagedSystem? ManagedSystem { get; set; }
    public string Label { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}

/// <summary>
/// Local URL matching rule used to suggest a system and label when pasting a reference link.
/// </summary>
public class UrlMatchRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ManagedSystemId { get; set; }
    public ManagedSystem? ManagedSystem { get; set; }
    public string Pattern { get; set; } = string.Empty;
    public UrlPatternType PatternType { get; set; } = UrlPatternType.Prefix;
    public string LabelTemplate { get; set; } = string.Empty;
    public int Priority { get; set; } = 100;
    public bool IsActive { get; set; } = true;
}

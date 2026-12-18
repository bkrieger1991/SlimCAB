using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Domain.Entities;

namespace SlimCAB.Infrastructure.Persistence;

/// <summary>
/// Shared EF Core database context supporting both SQLite and PostgreSQL providers.
/// </summary>
public class AppDbContext : DbContext, IAppDbContext
{
    public AppDbContext(DbContextOptions options) : base(options)
    {
    }

    public DbSet<Team> Teams => Set<Team>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<ManagedSystem> ManagedSystems => Set<ManagedSystem>();
    public DbSet<SystemSite> SystemSites => Set<SystemSite>();
    public DbSet<SystemChecklistItem> SystemChecklistItems => Set<SystemChecklistItem>();
    public DbSet<SystemDependency> SystemDependencies => Set<SystemDependency>();
    public DbSet<UrlMatchRule> UrlMatchRules => Set<UrlMatchRule>();
    public DbSet<ChangeRequest> ChangeRequests => Set<ChangeRequest>();
    public DbSet<ChangeAffectedSystem> ChangeAffectedSystems => Set<ChangeAffectedSystem>();
    public DbSet<ChangeAffectedSite> ChangeAffectedSites => Set<ChangeAffectedSite>();
    public DbSet<ChangeReferenceLink> ChangeReferenceLinks => Set<ChangeReferenceLink>();
    public DbSet<ChangeComment> ChangeComments => Set<ChangeComment>();
    public DbSet<ChangeTemplate> ChangeTemplates => Set<ChangeTemplate>();
    public DbSet<ChangeTemplateAffectedSystem> ChangeTemplateAffectedSystems => Set<ChangeTemplateAffectedSystem>();
    public DbSet<CabMeeting> CabMeetings => Set<CabMeeting>();
    public DbSet<CabMeetingItem> CabMeetingItems => Set<CabMeetingItem>();
    public DbSet<CabMeetingTeamAttendance> CabMeetingTeamAttendances => Set<CabMeetingTeamAttendance>();
    public DbSet<FreezeWindow> FreezeWindows => Set<FreezeWindow>();
    public DbSet<FreezeWindowSite> FreezeWindowSites => Set<FreezeWindowSite>();
    public DbSet<FreezeWindowSystem> FreezeWindowSystems => Set<FreezeWindowSystem>();
    public DbSet<CommentSnippet> CommentSnippets => Set<CommentSnippet>();
    public DbSet<ExternalIntegration> ExternalIntegrations => Set<ExternalIntegration>();
    public DbSet<InboundApiKey> InboundApiKeys => Set<InboundApiKey>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<AppUser> AppUsers => Set<AppUser>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}

/// <summary>
/// Design-time and runtime context subtype for SQLite migrations.
/// </summary>
public sealed class SqliteAppDbContext : AppDbContext
{
    public SqliteAppDbContext(DbContextOptions<SqliteAppDbContext> options) : base(options)
    {
    }
}

/// <summary>
/// Design-time and runtime context subtype for PostgreSQL migrations.
/// </summary>
public sealed class PostgreSqlAppDbContext : AppDbContext
{
    public PostgreSqlAppDbContext(DbContextOptions<PostgreSqlAppDbContext> options) : base(options)
    {
    }
}

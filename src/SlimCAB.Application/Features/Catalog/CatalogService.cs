using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;

namespace SlimCAB.Application.Features.Catalog;

public sealed record TeamDto(Guid Id, string Name, string ShortCode, string ColorHex, bool IsActive);
public sealed record SiteDto(Guid Id, string Name, string Code, bool IsGlobal, bool IsActive);

public sealed record SystemDto(
    Guid Id,
    string Name,
    string Code,
    string Description,
    Guid OwnerTeamId,
    string OwnerTeamName,
    string OwnerTeamShortCode,
    string OwnerTeamColor,
    SystemCriticality Criticality,
    bool IsActive,
    IReadOnlyList<Guid> SiteIds,
    IReadOnlyList<string> SiteNames,
    IReadOnlyList<string> ChecklistItems);

public sealed record DependencyDto(
    Guid Id,
    Guid SourceSystemId,
    string SourceCode,
    string SourceName,
    Guid TargetSystemId,
    string TargetCode,
    string TargetName,
    DependencyType DependencyType,
    string Notes);

public sealed record UrlMatchRuleDto(
    Guid Id,
    Guid ManagedSystemId,
    string SystemCode,
    string SystemName,
    string Pattern,
    UrlPatternType PatternType,
    string LabelTemplate,
    int Priority,
    bool IsActive);

public sealed record UpsertTeamRequest(Guid? Id, string Name, string ShortCode, string ColorHex);
public sealed record UpsertSiteRequest(Guid? Id, string Name, string Code, bool IsGlobal);
public sealed record UpsertSystemRequest(
    Guid? Id,
    string Name,
    string Code,
    string Description,
    Guid OwnerTeamId,
    SystemCriticality Criticality,
    IReadOnlyList<Guid> SiteIds,
    IReadOnlyList<string>? ChecklistItems = null);
public sealed record CreateDependencyRequest(
    Guid SourceSystemId,
    Guid TargetSystemId,
    DependencyType DependencyType,
    string Notes);
public sealed record UpdateDependencyRequest(
    Guid Id,
    Guid SourceSystemId,
    Guid TargetSystemId,
    DependencyType DependencyType,
    string Notes);
public sealed record UpsertUrlRuleRequest(
    Guid? Id,
    Guid ManagedSystemId,
    string Pattern,
    UrlPatternType PatternType,
    string LabelTemplate,
    int Priority);

/// <summary>
/// Manages master data for teams, sites, systems, dependencies, and URL matching rules.
/// </summary>
public sealed class CatalogService
{
    private readonly IAppDbContextFactory _dbFactory;
    private readonly DependencyGraphResolver _graphResolver;
    private readonly IAuditWriter? _auditWriter;

    public CatalogService(IAppDbContextFactory dbFactory, DependencyGraphResolver graphResolver, IAuditWriter? auditWriter = null)
    {
        _dbFactory = dbFactory;
        _graphResolver = graphResolver;
        _auditWriter = auditWriter;
    }

    private void GuardAdmin(CurrentUserInfo? actor)
    {
        if (actor is not null && actor.Role < UserRole.Admin)
        {
            throw new UnauthorizedAccessException("Administrator privileges are required to modify catalog data.");
        }
    }

    private void RecordAudit(IAppDbContext db, string entityType, Guid entityId, CurrentUserInfo? actor, string summary)
    {
        if (_auditWriter is not null && actor is not null)
        {
            _auditWriter.Record(db, AuditEventType.CatalogUpdated, entityType, entityId, actor, summary);
        }
    }

    public async Task<IReadOnlyList<TeamDto>> GetTeamsAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.Teams.AsNoTracking()
            .Where(t => includeInactive || t.IsActive)
            .OrderBy(t => t.Name)
            .Select(t => new TeamDto(t.Id, t.Name, t.ShortCode, t.ColorHex, t.IsActive))
            .ToListAsync(ct);
    }

    public async Task<Guid> UpsertTeamAsync(UpsertTeamRequest request, CancellationToken ct = default, CurrentUserInfo? actor = null)
    {
        GuardAdmin(actor);
        var color = string.IsNullOrWhiteSpace(request.ColorHex) ? "#3B82F6" : request.ColorHex.Trim();
        if (!UrlSafetyValidator.IsValidHexColor(color))
        {
            throw new ArgumentException("Team color must be a valid 6-digit hex color (e.g. #3B82F6).", nameof(request));
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var isNew = !request.Id.HasValue;
        Team entity;
        if (request.Id.HasValue)
        {
            entity = await db.Teams.FirstAsync(t => t.Id == request.Id.Value, ct);
        }
        else
        {
            entity = new Team();
            db.Teams.Add(entity);
        }

        entity.Name = request.Name.Trim();
        entity.ShortCode = request.ShortCode.Trim().ToUpperInvariant();
        entity.ColorHex = color;
        entity.IsActive = true;
        RecordAudit(db, nameof(Team), entity.Id, actor, $"{(isNew ? "Created" : "Updated")} team '{entity.Name}' ({entity.ShortCode})");
        await db.SaveChangesAsync(ct);
        return entity.Id;
    }

    public async Task ArchiveTeamAsync(Guid teamId, CancellationToken ct = default, CurrentUserInfo? actor = null)
    {
        GuardAdmin(actor);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var team = await db.Teams.FirstOrDefaultAsync(t => t.Id == teamId, ct);
        if (team is null) return;
        team.IsActive = false;
        RecordAudit(db, nameof(Team), team.Id, actor, $"Archived team '{team.Name}' ({team.ShortCode})");
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<SiteDto>> GetSitesAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.Sites.AsNoTracking()
            .Where(s => includeInactive || s.IsActive)
            .OrderByDescending(s => s.IsGlobal).ThenBy(s => s.Name)
            .Select(s => new SiteDto(s.Id, s.Name, s.Code, s.IsGlobal, s.IsActive))
            .ToListAsync(ct);
    }

    public async Task<Guid> UpsertSiteAsync(UpsertSiteRequest request, CancellationToken ct = default, CurrentUserInfo? actor = null)
    {
        GuardAdmin(actor);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var isNew = !request.Id.HasValue;
        Site entity;
        if (request.Id.HasValue)
        {
            entity = await db.Sites.FirstAsync(s => s.Id == request.Id.Value, ct);
        }
        else
        {
            entity = new Site();
            db.Sites.Add(entity);
        }

        entity.Name = request.Name.Trim();
        entity.Code = request.Code.Trim().ToUpperInvariant();
        entity.IsGlobal = request.IsGlobal;
        entity.IsActive = true;
        RecordAudit(db, nameof(Site), entity.Id, actor, $"{(isNew ? "Created" : "Updated")} site '{entity.Name}' ({entity.Code})");
        await db.SaveChangesAsync(ct);
        return entity.Id;
    }

    public async Task ArchiveSiteAsync(Guid siteId, CancellationToken ct = default, CurrentUserInfo? actor = null)
    {
        GuardAdmin(actor);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var site = await db.Sites.FirstOrDefaultAsync(s => s.Id == siteId, ct);
        if (site is null) return;
        site.IsActive = false;
        RecordAudit(db, nameof(Site), site.Id, actor, $"Archived site '{site.Name}' ({site.Code})");
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<SystemDto>> GetSystemsAsync(bool includeInactive = false, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var systems = await db.ManagedSystems
            .AsNoTracking()
            .Include(s => s.OwnerTeam)
            .Include(s => s.SystemSites).ThenInclude(ss => ss.Site)
            .Include(s => s.ChecklistItems)
            .Where(s => includeInactive || s.IsActive)
            .OrderBy(s => s.Name)
            .ToListAsync(ct);

        return systems.Select(s => new SystemDto(
            s.Id,
            s.Name,
            s.Code,
            s.Description,
            s.OwnerTeamId,
            s.OwnerTeam?.Name ?? string.Empty,
            s.OwnerTeam?.ShortCode ?? string.Empty,
            s.OwnerTeam?.ColorHex ?? "#3B82F6",
            s.Criticality,
            s.IsActive,
            s.SystemSites.Select(ss => ss.SiteId).ToList(),
            s.SystemSites.Select(ss => ss.Site?.Name ?? string.Empty).Where(n => n.Length > 0).ToList(),
            s.ChecklistItems.OrderBy(ci => ci.SortOrder).ThenBy(ci => ci.Label).Select(ci => ci.Label).ToList()))
            .ToList();
    }

    public async Task<Guid> UpsertSystemAsync(UpsertSystemRequest request, CancellationToken ct = default, CurrentUserInfo? actor = null)
    {
        GuardAdmin(actor);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var isNew = !request.Id.HasValue;
        var targetSiteIds = request.SiteIds.Where(id => id != Guid.Empty).Distinct().ToList();
        var targetSiteSet = targetSiteIds.ToHashSet();

        ManagedSystem entity;
        if (request.Id.HasValue)
        {
            entity = await db.ManagedSystems
                .Include(s => s.SystemSites)
                .Include(s => s.ChecklistItems)
                .FirstAsync(s => s.Id == request.Id.Value, ct);

            var removedSites = entity.SystemSites
                .Where(ss => !targetSiteSet.Contains(ss.SiteId))
                .ToList();
            if (removedSites.Count > 0)
            {
                db.SystemSites.RemoveRange(removedSites);
            }

            if (request.ChecklistItems is not null)
            {
                var oldChecklist = entity.ChecklistItems.ToList();
                if (oldChecklist.Count > 0)
                {
                    db.SystemChecklistItems.RemoveRange(oldChecklist);
                }
            }
        }
        else
        {
            entity = new ManagedSystem();
            db.ManagedSystems.Add(entity);
        }

        entity.Name = request.Name.Trim();
        entity.Code = request.Code.Trim().ToUpperInvariant();
        entity.Description = request.Description.Trim();
        entity.OwnerTeamId = request.OwnerTeamId;
        entity.Criticality = request.Criticality;
        entity.IsActive = true;

        var existingSiteIds = entity.SystemSites.Select(ss => ss.SiteId).ToHashSet();
        foreach (var siteId in targetSiteIds.Where(id => !existingSiteIds.Contains(id)))
        {
            db.SystemSites.Add(new SystemSite { ManagedSystemId = entity.Id, SiteId = siteId });
        }

        if (request.ChecklistItems is not null)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var order = 10;
            foreach (var raw in request.ChecklistItems)
            {
                var clean = raw?.Trim();
                if (string.IsNullOrWhiteSpace(clean) || !seen.Add(clean))
                {
                    continue;
                }

                db.SystemChecklistItems.Add(new SystemChecklistItem
                {
                    ManagedSystemId = entity.Id,
                    Label = clean,
                    SortOrder = order
                });
                order += 10;
            }
        }

        RecordAudit(db, nameof(ManagedSystem), entity.Id, actor, $"{(isNew ? "Created" : "Updated")} system '{entity.Code}' (Criticality: {entity.Criticality})");
        await db.SaveChangesAsync(ct);
        return entity.Id;
    }

    public async Task ArchiveSystemAsync(Guid systemId, CancellationToken ct = default, CurrentUserInfo? actor = null)
    {
        GuardAdmin(actor);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var sys = await db.ManagedSystems.FirstOrDefaultAsync(s => s.Id == systemId, ct);
        if (sys is null) return;
        sys.IsActive = false;
        RecordAudit(db, nameof(ManagedSystem), sys.Id, actor, $"Archived system '{sys.Code}'");
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<DependencyDto>> GetDependenciesAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.SystemDependencies.AsNoTracking()
            .Include(d => d.SourceSystem)
            .Include(d => d.TargetSystem)
            .OrderBy(d => d.SourceSystem!.Code)
            .Select(d => new DependencyDto(
                d.Id,
                d.SourceSystemId,
                d.SourceSystem!.Code,
                d.SourceSystem.Name,
                d.TargetSystemId,
                d.TargetSystem!.Code,
                d.TargetSystem.Name,
                d.DependencyType,
                d.Notes))
            .ToListAsync(ct);
    }

    public async Task<(bool Success, string? Error)> AddDependencyAsync(CreateDependencyRequest request, CancellationToken ct = default, CurrentUserInfo? actor = null)
    {
        GuardAdmin(actor);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var existing = await db.SystemDependencies.AsNoTracking().ToListAsync(ct);

        if (existing.Any(d => d.SourceSystemId == request.SourceSystemId && d.TargetSystemId == request.TargetSystemId))
        {
            return (false, "This dependency relationship already exists.");
        }

        if (_graphResolver.WouldCreateCycle(request.SourceSystemId, request.TargetSystemId, existing))
        {
            return (false, "Cannot add dependency because it would create a circular dependency.");
        }

        var dep = new SystemDependency
        {
            SourceSystemId = request.SourceSystemId,
            TargetSystemId = request.TargetSystemId,
            DependencyType = request.DependencyType,
            Notes = request.Notes.Trim()
        };
        db.SystemDependencies.Add(dep);
        RecordAudit(db, nameof(SystemDependency), dep.Id, actor, $"Added {dep.DependencyType} dependency");
        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task<(bool Success, string? Error)> UpdateDependencyAsync(UpdateDependencyRequest request, CancellationToken ct = default, CurrentUserInfo? actor = null)
    {
        GuardAdmin(actor);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.SystemDependencies.FirstOrDefaultAsync(d => d.Id == request.Id, ct);
        if (entity is null)
        {
            return (false, "Dependency not found.");
        }

        var others = await db.SystemDependencies.AsNoTracking()
            .Where(d => d.Id != request.Id)
            .ToListAsync(ct);

        if (others.Any(d => d.SourceSystemId == request.SourceSystemId && d.TargetSystemId == request.TargetSystemId))
        {
            return (false, "This dependency relationship already exists.");
        }

        if (_graphResolver.WouldCreateCycle(request.SourceSystemId, request.TargetSystemId, others))
        {
            return (false, "Cannot save dependency because it would create a circular dependency.");
        }

        entity.SourceSystemId = request.SourceSystemId;
        entity.TargetSystemId = request.TargetSystemId;
        entity.DependencyType = request.DependencyType;
        entity.Notes = request.Notes.Trim();

        RecordAudit(db, nameof(SystemDependency), entity.Id, actor, $"Updated {entity.DependencyType} dependency");
        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task DeleteDependencyAsync(Guid dependencyId, CancellationToken ct = default, CurrentUserInfo? actor = null)
    {
        GuardAdmin(actor);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var dep = await db.SystemDependencies.FirstOrDefaultAsync(d => d.Id == dependencyId, ct);
        if (dep is null) return;
        db.SystemDependencies.Remove(dep);
        RecordAudit(db, nameof(SystemDependency), dep.Id, actor, "Deleted system dependency");
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<UrlMatchRuleDto>> GetUrlRulesAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        return await db.UrlMatchRules.AsNoTracking()
            .Include(r => r.ManagedSystem)
            .Where(r => r.IsActive)
            .OrderBy(r => r.Priority)
            .Select(r => new UrlMatchRuleDto(
                r.Id,
                r.ManagedSystemId,
                r.ManagedSystem!.Code,
                r.ManagedSystem.Name,
                r.Pattern,
                r.PatternType,
                r.LabelTemplate,
                r.Priority,
                r.IsActive))
            .ToListAsync(ct);
    }

    public async Task<Guid> UpsertUrlRuleAsync(UpsertUrlRuleRequest request, CancellationToken ct = default, CurrentUserInfo? actor = null)
    {
        GuardAdmin(actor);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var isNew = !request.Id.HasValue;
        UrlMatchRule entity;
        if (request.Id.HasValue)
        {
            entity = await db.UrlMatchRules.FirstAsync(r => r.Id == request.Id.Value, ct);
        }
        else
        {
            entity = new UrlMatchRule();
            db.UrlMatchRules.Add(entity);
        }

        entity.ManagedSystemId = request.ManagedSystemId;
        entity.Pattern = request.Pattern.Trim();
        entity.PatternType = request.PatternType;
        entity.LabelTemplate = request.LabelTemplate.Trim();
        entity.Priority = request.Priority;
        entity.IsActive = true;
        RecordAudit(db, nameof(UrlMatchRule), entity.Id, actor, $"{(isNew ? "Created" : "Updated")} URL match rule '{entity.Pattern}'");
        await db.SaveChangesAsync(ct);
        return entity.Id;
    }

    public async Task DeleteUrlRuleAsync(Guid ruleId, CancellationToken ct = default, CurrentUserInfo? actor = null)
    {
        GuardAdmin(actor);
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var rule = await db.UrlMatchRules.FirstOrDefaultAsync(r => r.Id == ruleId, ct);
        if (rule is null) return;
        rule.IsActive = false;
        RecordAudit(db, nameof(UrlMatchRule), rule.Id, actor, $"Archived URL match rule '{rule.Pattern}'");
        await db.SaveChangesAsync(ct);
    }
}

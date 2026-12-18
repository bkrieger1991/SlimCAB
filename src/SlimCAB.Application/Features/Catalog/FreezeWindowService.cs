using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Application.Features.Catalog;

public sealed record FreezeWindowDto(
    Guid Id,
    string Title,
    string Reason,
    DateTime StartUtc,
    DateTime EndUtc,
    FreezeSeverity Severity,
    bool AppliesToAllSystems,
    bool IsActive,
    IReadOnlyList<Guid> TargetSiteIds,
    IReadOnlyList<string> TargetSiteNames,
    IReadOnlyList<Guid> TargetSystemIds,
    IReadOnlyList<string> TargetSystemCodes);

public sealed record UpsertFreezeWindowRequest(
    Guid? Id,
    string Title,
    string Reason,
    DateTime StartUtc,
    DateTime EndUtc,
    FreezeSeverity Severity,
    bool AppliesToAllSystems,
    IReadOnlyList<Guid> TargetSiteIds,
    IReadOnlyList<Guid> TargetSystemIds);

/// <summary>
/// Manages change freeze and blackout windows across systems and sites.
/// </summary>
public sealed class FreezeWindowService
{
    private readonly IAppDbContextFactory _dbFactory;
    private readonly IAuditWriter? _auditWriter;

    public FreezeWindowService(IAppDbContextFactory dbFactory, IAuditWriter? auditWriter = null)
    {
        _dbFactory = dbFactory;
        _auditWriter = auditWriter;
    }

    public async Task<IReadOnlyList<FreezeWindowDto>> GetFreezeWindowsAsync(CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var items = await db.FreezeWindows.AsNoTracking()
            .Include(f => f.TargetSites).ThenInclude(fs => fs.Site)
            .Include(f => f.TargetSystems).ThenInclude(fs => fs.ManagedSystem)
            .Where(f => f.IsActive)
            .OrderByDescending(f => f.StartUtc)
            .ToListAsync(ct);

        return items.Select(f => new FreezeWindowDto(
            f.Id,
            f.Title,
            f.Reason,
            f.StartUtc,
            f.EndUtc,
            f.Severity,
            f.AppliesToAllSystems,
            f.IsActive,
            f.TargetSites.Select(s => s.SiteId).ToList(),
            f.TargetSites.Select(s => s.Site?.Name ?? string.Empty).Where(n => n.Length > 0).ToList(),
            f.TargetSystems.Select(s => s.ManagedSystemId).ToList(),
            f.TargetSystems.Select(s => s.ManagedSystem?.Code ?? string.Empty).Where(c => c.Length > 0).ToList()))
            .ToList();
    }

    public async Task<Guid> UpsertAsync(UpsertFreezeWindowRequest request, CancellationToken ct = default, CurrentUserInfo? actor = null)
    {
        if (actor is not null && actor.Role < UserRole.Admin)
        {
            throw new UnauthorizedAccessException("Administrator privileges are required to modify freeze windows.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var isNew = !request.Id.HasValue;
        var targetSiteIds = request.AppliesToAllSystems
            ? []
            : request.TargetSiteIds.Where(id => id != Guid.Empty).Distinct().ToList();
        var targetSystemIds = request.AppliesToAllSystems
            ? []
            : request.TargetSystemIds.Where(id => id != Guid.Empty).Distinct().ToList();
        var targetSiteSet = targetSiteIds.ToHashSet();
        var targetSystemSet = targetSystemIds.ToHashSet();

        FreezeWindow entity;
        if (request.Id.HasValue)
        {
            entity = await db.FreezeWindows
                .Include(f => f.TargetSites)
                .Include(f => f.TargetSystems)
                .FirstAsync(f => f.Id == request.Id.Value, ct);

            var removedSites = entity.TargetSites
                .Where(s => !targetSiteSet.Contains(s.SiteId))
                .ToList();
            if (removedSites.Count > 0)
            {
                db.FreezeWindowSites.RemoveRange(removedSites);
            }

            var removedSystems = entity.TargetSystems
                .Where(s => !targetSystemSet.Contains(s.ManagedSystemId))
                .ToList();
            if (removedSystems.Count > 0)
            {
                db.FreezeWindowSystems.RemoveRange(removedSystems);
            }
        }
        else
        {
            entity = new FreezeWindow();
            db.FreezeWindows.Add(entity);
        }

        entity.Title = request.Title.Trim();
        entity.Reason = request.Reason.Trim();
        entity.StartUtc = DateTime.SpecifyKind(request.StartUtc, DateTimeKind.Utc);
        entity.EndUtc = DateTime.SpecifyKind(request.EndUtc, DateTimeKind.Utc);
        entity.Severity = request.Severity;
        entity.AppliesToAllSystems = request.AppliesToAllSystems;
        entity.IsActive = true;

        var existingSiteIds = entity.TargetSites.Select(s => s.SiteId).ToHashSet();
        foreach (var siteId in targetSiteIds.Where(id => !existingSiteIds.Contains(id)))
        {
            db.FreezeWindowSites.Add(new FreezeWindowSite { FreezeWindowId = entity.Id, SiteId = siteId });
        }

        var existingSystemIds = entity.TargetSystems.Select(s => s.ManagedSystemId).ToHashSet();
        foreach (var systemId in targetSystemIds.Where(id => !existingSystemIds.Contains(id)))
        {
            db.FreezeWindowSystems.Add(new FreezeWindowSystem { FreezeWindowId = entity.Id, ManagedSystemId = systemId });
        }

        if (_auditWriter is not null && actor is not null)
        {
            _auditWriter.Record(
                db,
                AuditEventType.FreezeWindowUpdated,
                nameof(FreezeWindow),
                entity.Id,
                actor,
                $"{(isNew ? "Created" : "Updated")} freeze window '{entity.Title}' ({entity.Severity})");
        }

        await db.SaveChangesAsync(ct);
        return entity.Id;
    }

    public async Task ArchiveAsync(Guid id, CancellationToken ct = default, CurrentUserInfo? actor = null)
    {
        if (actor is not null && actor.Role < UserRole.Admin)
        {
            throw new UnauthorizedAccessException("Administrator privileges are required to archive freeze windows.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var fw = await db.FreezeWindows.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (fw is null) return;
        fw.IsActive = false;

        if (_auditWriter is not null && actor is not null)
        {
            _auditWriter.Record(
                db,
                AuditEventType.FreezeWindowUpdated,
                nameof(FreezeWindow),
                fw.Id,
                actor,
                $"Archived freeze window '{fw.Title}' ({fw.Severity})");
        }

        await db.SaveChangesAsync(ct);
    }
}

using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Application.Features.Changes;

public sealed record ChangeTemplateDto(
    Guid Id,
    string Name,
    Guid TeamId,
    string TeamName,
    IReadOnlyList<AffectedSystemRefDto> AffectedSystems,
    ChangeCategory DefaultCategory,
    ImpactLevel DefaultImpactLevel,
    int DefaultDowntimeMinutes,
    RiskLevel DefaultRiskLevel,
    string DefaultTitle,
    string DefaultSummary,
    string DefaultRollbackNotes,
    int DefaultDurationMinutes)
{
    public string SystemCodesDisplay => AffectedSystems.Count == 0
        ? "-"
        : string.Join(", ", AffectedSystems.Select(s => s.Code));
}

public sealed record CreateChangeTemplateRequest(
    string Name,
    Guid TeamId,
    IReadOnlyList<Guid> AffectedSystemIds,
    ChangeCategory DefaultCategory,
    ImpactLevel DefaultImpactLevel,
    int DefaultDowntimeMinutes,
    RiskLevel DefaultRiskLevel,
    string DefaultTitle,
    string DefaultSummary,
    string DefaultRollbackNotes,
    int DefaultDurationMinutes = 30);

public sealed record UpdateChangeTemplateRequest(
    Guid Id,
    string Name,
    Guid TeamId,
    IReadOnlyList<Guid> AffectedSystemIds,
    ChangeCategory DefaultCategory,
    ImpactLevel DefaultImpactLevel,
    int DefaultDowntimeMinutes,
    RiskLevel DefaultRiskLevel,
    string DefaultTitle,
    string DefaultSummary,
    string DefaultRollbackNotes,
    int DefaultDurationMinutes = 30);

/// <summary>
/// Manages reusable change templates for quickly creating ad-hoc or recurring changes with any target date.
/// </summary>
public sealed class ChangeTemplateService
{
    private readonly IAppDbContextFactory _dbFactory;
    private readonly IAuditWriter _auditWriter;

    public ChangeTemplateService(
        IAppDbContextFactory dbFactory,
        IAuditWriter auditWriter)
    {
        _dbFactory = dbFactory;
        _auditWriter = auditWriter;
    }

    public async Task<IReadOnlyList<ChangeTemplateDto>> GetTemplatesAsync(Guid? teamId = null, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var query = db.ChangeTemplates.AsNoTracking()
            .Include(t => t.Team)
            .Include(t => t.AffectedSystems).ThenInclude(s => s.ManagedSystem)
            .Where(t => t.IsActive);

        if (teamId.HasValue)
        {
            query = query.Where(t => t.TeamId == teamId.Value);
        }

        var list = await query.OrderBy(t => t.Name).ToListAsync(ct);
        return list.Select(MapDto).ToList();
    }

    public async Task<ChangeTemplateDto?> GetByIdAsync(Guid templateId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.ChangeTemplates.AsNoTracking()
            .Include(t => t.Team)
            .Include(t => t.AffectedSystems).ThenInclude(s => s.ManagedSystem)
            .FirstOrDefaultAsync(t => t.Id == templateId && t.IsActive, ct);

        return entity is null ? null : MapDto(entity);
    }

    private static ChangeTemplateDto MapDto(ChangeTemplate t)
    {
        var systems = t.AffectedSystems
            .Where(s => s.ManagedSystem is not null)
            .OrderBy(s => s.ManagedSystem!.Code)
            .Select(s => new AffectedSystemRefDto(
                s.ManagedSystemId,
                s.ManagedSystem!.Code,
                s.ManagedSystem.Name,
                s.ManagedSystem.Criticality))
            .ToList();

        return new ChangeTemplateDto(
            t.Id,
            t.Name,
            t.TeamId,
            t.Team?.Name ?? string.Empty,
            systems,
            t.DefaultCategory,
            t.DefaultImpactLevel,
            t.DefaultDowntimeMinutes,
            t.DefaultRiskLevel,
            t.DefaultTitle,
            t.DefaultSummary,
            t.DefaultRollbackNotes,
            t.DurationMinutes);
    }

    public async Task<(bool Success, Guid? TemplateId, string? Error)> CreateAsync(
        CreateChangeTemplateRequest request,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.TeamMember)
        {
            return (false, null, "You do not have permission to create change templates.");
        }

        if (!actor.CanManageAllTeams && !actor.TeamId.HasValue)
        {
            return (false, null, "Your account is not assigned to a team. Contact an administrator.");
        }

        if (!actor.CanManageTeam(request.TeamId))
        {
            return (false, null, "You can only create change templates for your own team.");
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return (false, null, "Template name is required.");
        }

        if (string.IsNullOrWhiteSpace(request.DefaultTitle))
        {
            return (false, null, "Default change title is required.");
        }

        var systemIds = request.AffectedSystemIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (systemIds.Count == 0)
        {
            return (false, null, "Select at least one affected system.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = new ChangeTemplate
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            TeamId = request.TeamId,
            DefaultCategory = request.DefaultCategory,
            DefaultImpactLevel = request.DefaultImpactLevel,
            DefaultDowntimeMinutes = request.DefaultImpactLevel == ImpactLevel.None ? 0 : Math.Max(0, request.DefaultDowntimeMinutes),
            DefaultRiskLevel = request.DefaultRiskLevel,
            DefaultTitle = request.DefaultTitle.Trim(),
            DefaultSummary = request.DefaultSummary.Trim(),
            DefaultRollbackNotes = request.DefaultRollbackNotes.Trim(),
            DurationMinutes = Math.Max(5, request.DefaultDurationMinutes),
            IsActive = true
        };

        foreach (var sysId in systemIds)
        {
            entity.AffectedSystems.Add(new ChangeTemplateAffectedSystem
            {
                ChangeTemplateId = entity.Id,
                ManagedSystemId = sysId
            });
        }

        db.ChangeTemplates.Add(entity);
        _auditWriter.Record(
            db,
            AuditEventType.Created,
            nameof(ChangeTemplate),
            entity.Id,
            actor,
            $"Change template \"{entity.Name}\" created",
            details: new { entity.Name, entity.TeamId });

        await db.SaveChangesAsync(ct);
        return (true, entity.Id, null);
    }

    public async Task<(bool Success, string? Error)> UpdateAsync(
        UpdateChangeTemplateRequest request,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return (false, "Template name is required.");
        }

        if (string.IsNullOrWhiteSpace(request.DefaultTitle))
        {
            return (false, "Default change title is required.");
        }

        var targetSystemIds = request.AffectedSystemIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (targetSystemIds.Count == 0)
        {
            return (false, "Select at least one affected system.");
        }

        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.ChangeTemplates
            .Include(t => t.AffectedSystems)
            .FirstOrDefaultAsync(t => t.Id == request.Id && t.IsActive, ct);

        if (entity is null)
        {
            return (false, "Change template not found.");
        }

        if (!actor.CanManageTeam(entity.TeamId))
        {
            return (false, "You can only edit change templates belonging to your own team.");
        }

        if (!actor.CanManageTeam(request.TeamId))
        {
            return (false, "You cannot reassign a change template to another team.");
        }

        var validSystemIds = await db.ManagedSystems.AsNoTracking()
            .Where(s => targetSystemIds.Contains(s.Id))
            .Select(s => s.Id)
            .ToListAsync(ct);

        if (validSystemIds.Count == 0)
        {
            return (false, "Select at least one valid affected system.");
        }

        var validSystemSet = validSystemIds.ToHashSet();

        entity.Name = request.Name.Trim();
        entity.TeamId = request.TeamId;
        entity.DefaultCategory = request.DefaultCategory;
        entity.DefaultImpactLevel = request.DefaultImpactLevel;
        entity.DefaultDowntimeMinutes = request.DefaultImpactLevel == ImpactLevel.None ? 0 : Math.Max(0, request.DefaultDowntimeMinutes);
        entity.DefaultRiskLevel = request.DefaultRiskLevel;
        entity.DefaultTitle = request.DefaultTitle.Trim();
        entity.DefaultSummary = request.DefaultSummary.Trim();
        entity.DefaultRollbackNotes = request.DefaultRollbackNotes.Trim();
        entity.DurationMinutes = Math.Max(5, request.DefaultDurationMinutes);

        var removedSystems = entity.AffectedSystems
            .Where(s => !validSystemSet.Contains(s.ManagedSystemId))
            .ToList();
        if (removedSystems.Count > 0)
        {
            db.ChangeTemplateAffectedSystems.RemoveRange(removedSystems);
        }

        var existingSystemIds = entity.AffectedSystems.Select(s => s.ManagedSystemId).ToHashSet();
        foreach (var sysId in validSystemIds.Where(id => !existingSystemIds.Contains(id)))
        {
            db.ChangeTemplateAffectedSystems.Add(new ChangeTemplateAffectedSystem
            {
                ChangeTemplateId = entity.Id,
                ManagedSystemId = sysId
            });
        }

        _auditWriter.Record(
            db,
            AuditEventType.Updated,
            nameof(ChangeTemplate),
            entity.Id,
            actor,
            $"Change template \"{entity.Name}\" updated",
            details: new { entity.Name, entity.DurationMinutes });

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task<(bool Success, string? Error)> ArchiveAsync(
        Guid templateId,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var template = await db.ChangeTemplates.FirstOrDefaultAsync(t => t.Id == templateId, ct);
        if (template is null)
        {
            return (false, "Change template not found.");
        }

        if (!actor.CanManageTeam(template.TeamId))
        {
            return (false, "You can only archive change templates belonging to your own team.");
        }

        template.IsActive = false;
        _auditWriter.Record(
            db,
            AuditEventType.Updated,
            nameof(ChangeTemplate),
            template.Id,
            actor,
            $"Change template \"{template.Name}\" archived");

        await db.SaveChangesAsync(ct);
        return (true, null);
    }
}

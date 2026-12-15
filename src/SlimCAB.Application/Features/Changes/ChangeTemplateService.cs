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
    RecurrencePattern RecurrencePattern,
    DayOfWeek DayOfWeek,
    int StartHourUtc,
    int StartMinuteUtc,
    int DurationMinutes,
    DateTime? NextOccurrenceUtc)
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
    RecurrencePattern RecurrencePattern,
    DayOfWeek DayOfWeek,
    int StartHourUtc,
    int StartMinuteUtc,
    int DurationMinutes);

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
    RecurrencePattern RecurrencePattern,
    DayOfWeek DayOfWeek,
    int StartHourUtc,
    int StartMinuteUtc,
    int DurationMinutes);

/// <summary>
/// Manages recurring change series templates, occurrence calculation, draft generation, and 1-click skips.
/// </summary>
public sealed class ChangeTemplateService
{
    private readonly IAppDbContextFactory _dbFactory;
    private readonly IAuditWriter _auditWriter;
    private readonly IDateTimeProvider _clock;

    public ChangeTemplateService(
        IAppDbContextFactory dbFactory,
        IAuditWriter auditWriter,
        IDateTimeProvider clock)
    {
        _dbFactory = dbFactory;
        _auditWriter = auditWriter;
        _clock = clock;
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
        var now = _clock.UtcNow;

        return list.Select(t => MapDto(t, now)).ToList();
    }

    public async Task<ChangeTemplateDto?> GetByIdAsync(Guid templateId, CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var entity = await db.ChangeTemplates.AsNoTracking()
            .Include(t => t.Team)
            .Include(t => t.AffectedSystems).ThenInclude(s => s.ManagedSystem)
            .FirstOrDefaultAsync(t => t.Id == templateId && t.IsActive, ct);

        return entity is null ? null : MapDto(entity, _clock.UtcNow);
    }

    private static ChangeTemplateDto MapDto(ChangeTemplate t, DateTime now)
    {
        var next = CalculateUpcomingOccurrences(t, now, 45).FirstOrDefault();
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
            t.RecurrencePattern,
            t.DayOfWeek,
            t.StartHourUtc,
            t.StartMinuteUtc,
            t.DurationMinutes,
            next == default ? null : next);
    }

    public async Task<(bool Success, Guid? TemplateId, string? Error)> CreateAsync(
        CreateChangeTemplateRequest request,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        if (actor.Role < UserRole.TeamMember)
        {
            return (false, null, "You do not have permission to create recurring series.");
        }

        if (!actor.CanManageAllTeams && !actor.TeamId.HasValue)
        {
            return (false, null, "Your account is not assigned to a team. Contact an administrator.");
        }

        if (!actor.CanManageTeam(request.TeamId))
        {
            return (false, null, "You can only create recurring series for your own team.");
        }

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return (false, null, "Series name is required.");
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
            RecurrencePattern = request.RecurrencePattern,
            DayOfWeek = request.DayOfWeek,
            StartHourUtc = Math.Clamp(request.StartHourUtc, 0, 23),
            StartMinuteUtc = Math.Clamp(request.StartMinuteUtc, 0, 59),
            DurationMinutes = Math.Max(5, request.DurationMinutes),
            AnchorDateUtc = DateTime.SpecifyKind(_clock.UtcNow.Date, DateTimeKind.Utc),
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
            $"Recurring series \"{entity.Name}\" created",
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
            return (false, "Series name is required.");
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
            return (false, "Recurring series not found.");
        }

        if (!actor.CanManageTeam(entity.TeamId))
        {
            return (false, "You can only edit recurring series belonging to your own team.");
        }

        if (!actor.CanManageTeam(request.TeamId))
        {
            return (false, "You cannot reassign a recurring series to another team.");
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
        entity.RecurrencePattern = request.RecurrencePattern;
        entity.DayOfWeek = request.DayOfWeek;
        entity.StartHourUtc = Math.Clamp(request.StartHourUtc, 0, 23);
        entity.StartMinuteUtc = Math.Clamp(request.StartMinuteUtc, 0, 59);
        entity.DurationMinutes = Math.Max(5, request.DurationMinutes);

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
            $"Recurring series \"{entity.Name}\" updated",
            details: new
            {
                entity.Name,
                Recurrence = entity.RecurrencePattern.ToString(),
                Day = entity.DayOfWeek.ToString(),
                entity.StartHourUtc,
                entity.StartMinuteUtc,
                entity.DurationMinutes
            });

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public async Task<int> GenerateUpcomingDraftsAsync(
        Guid templateId,
        CurrentUserInfo actor,
        int horizonDays = 30,
        CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var template = await db.ChangeTemplates
            .Include(t => t.AffectedSystems)
            .FirstOrDefaultAsync(t => t.Id == templateId && t.IsActive, ct);
        if (template is null || !actor.CanManageTeam(template.TeamId)) return 0;

        var now = _clock.UtcNow;
        var occurrences = CalculateUpcomingOccurrences(template, now, horizonDays);
        if (occurrences.Count == 0) return 0;

        var existingDates = await db.ChangeRequests.AsNoTracking()
            .Where(c => c.TemplateId == templateId && c.SeriesOccurrenceDateUtc.HasValue && c.Status != ChangeStatus.Canceled)
            .Select(c => c.SeriesOccurrenceDateUtc!.Value.Date)
            .ToListAsync(ct);
        var existingSet = existingDates.ToHashSet();

        var createdCount = 0;
        foreach (var occStart in occurrences)
        {
            if (existingSet.Contains(occStart.Date))
            {
                continue;
            }

            var draft = new ChangeRequest
            {
                Id = Guid.NewGuid(),
                Title = $"{template.DefaultTitle} ({occStart:yyyy-MM-dd})",
                Summary = template.DefaultSummary,
                SubmittingTeamId = template.TeamId,
                Category = template.DefaultCategory,
                Status = ChangeStatus.Draft,
                PlannedStartUtc = occStart,
                PlannedEndUtc = occStart.AddMinutes(template.DurationMinutes),
                ImpactLevel = template.DefaultImpactLevel,
                DowntimeMinutes = template.DefaultImpactLevel == ImpactLevel.None ? 0 : template.DefaultDowntimeMinutes,
                RiskLevel = template.DefaultRiskLevel,
                TestStatus = TestStatus.TestedOnStaging,
                RollbackCapability = RollbackCapability.AutomatedOrSimple,
                RollbackNotes = template.DefaultRollbackNotes,
                TemplateId = template.Id,
                SeriesOccurrenceDateUtc = occStart,
                CreatedByUserId = actor.UserId,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            foreach (var sys in template.AffectedSystems)
            {
                draft.AffectedSystems.Add(new ChangeAffectedSystem
                {
                    ChangeRequestId = draft.Id,
                    ManagedSystemId = sys.ManagedSystemId
                });
            }

            db.ChangeRequests.Add(draft);
            _auditWriter.Record(
                db,
                AuditEventType.Created,
                nameof(ChangeRequest),
                draft.Id,
                actor,
                $"Generated recurring draft from series \"{template.Name}\"",
                changeRequestId: draft.Id);
            createdCount++;
        }

        if (createdCount > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return createdCount;
    }

    public async Task<DateTime?> SkipNextOccurrenceAsync(
        Guid templateId,
        CurrentUserInfo actor,
        CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);
        var template = await db.ChangeTemplates.FirstOrDefaultAsync(t => t.Id == templateId && t.IsActive, ct);
        if (template is null || !actor.CanManageTeam(template.TeamId)) return null;

        var next = CalculateUpcomingOccurrences(template, _clock.UtcNow, 45).FirstOrDefault();
        if (next == default) return null;

        var skipped = ParseSkippedDates(template.SkippedDatesCsv);
        var dateToken = next.ToString("yyyy-MM-dd");
        if (!skipped.Contains(dateToken))
        {
            skipped.Add(dateToken);
            template.SkippedDatesCsv = string.Join(",", skipped.OrderBy(x => x));
        }

        var existingDrafts = await db.ChangeRequests
            .Where(c => c.TemplateId == templateId
                && c.Status == ChangeStatus.Draft
                && c.SeriesOccurrenceDateUtc.HasValue
                && c.SeriesOccurrenceDateUtc.Value.Date == next.Date)
            .ToListAsync(ct);

        foreach (var draft in existingDrafts)
        {
            draft.Status = ChangeStatus.Canceled;
            draft.UpdatedAtUtc = _clock.UtcNow;
            _auditWriter.Record(
                db,
                AuditEventType.Canceled,
                nameof(ChangeRequest),
                draft.Id,
                actor,
                $"Skipped recurring occurrence ({dateToken})",
                changeRequestId: draft.Id);
        }

        await db.SaveChangesAsync(ct);
        return next;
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
            return (false, "Recurring series not found.");
        }

        if (!actor.CanManageTeam(template.TeamId))
        {
            return (false, "You can only archive recurring series belonging to your own team.");
        }

        template.IsActive = false;
        _auditWriter.Record(
            db,
            AuditEventType.Updated,
            nameof(ChangeTemplate),
            template.Id,
            actor,
            $"Recurring series \"{template.Name}\" archived");

        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public static IReadOnlyList<DateTime> CalculateUpcomingOccurrences(
        ChangeTemplate template,
        DateTime fromUtc,
        int horizonDays = 30)
    {
        var skipped = ParseSkippedDates(template.SkippedDatesCsv);
        var endDate = fromUtc.Date.AddDays(horizonDays);
        var anchorMatch = FirstMatchingDayOnOrAfter(template.AnchorDateUtc.Date, template.DayOfWeek);
        var results = new List<DateTime>();

        if (template.RecurrencePattern == RecurrencePattern.Monthly)
        {
            var cursorMonth = new DateTime(fromUtc.Year, fromUtc.Month, 1, 0, 0, 0, DateTimeKind.Utc);
            while (cursorMonth <= endDate)
            {
                var occDate = FirstMatchingDayOnOrAfter(cursorMonth, template.DayOfWeek);
                var occUtc = DateTime.SpecifyKind(occDate.AddHours(template.StartHourUtc).AddMinutes(template.StartMinuteUtc), DateTimeKind.Utc);
                if (occUtc >= fromUtc && occDate <= endDate && !skipped.Contains(occDate.ToString("yyyy-MM-dd")))
                {
                    results.Add(occUtc);
                }
                cursorMonth = cursorMonth.AddMonths(1);
            }
            return results;
        }

        var stepDays = template.RecurrencePattern == RecurrencePattern.BiWeekly ? 14 : 7;
        var currentDate = FirstMatchingDayOnOrAfter(fromUtc.Date, template.DayOfWeek);

        if (template.RecurrencePattern == RecurrencePattern.BiWeekly)
        {
            var diffDays = (currentDate - anchorMatch).Days;
            if (Math.Abs(diffDays) % 14 != 0)
            {
                currentDate = currentDate.AddDays(7);
            }
        }

        while (currentDate <= endDate)
        {
            var occUtc = DateTime.SpecifyKind(currentDate.AddHours(template.StartHourUtc).AddMinutes(template.StartMinuteUtc), DateTimeKind.Utc);
            if (occUtc >= fromUtc && !skipped.Contains(currentDate.ToString("yyyy-MM-dd")))
            {
                results.Add(occUtc);
            }
            currentDate = currentDate.AddDays(stepDays);
        }

        return results;
    }

    private static DateTime FirstMatchingDayOnOrAfter(DateTime start, DayOfWeek target)
    {
        var delta = ((int)target - (int)start.DayOfWeek + 7) % 7;
        return start.AddDays(delta);
    }

    private static HashSet<string> ParseSkippedDates(string csv)
        => string.IsNullOrWhiteSpace(csv)
            ? new HashSet<string>(StringComparer.Ordinal)
            : csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToHashSet(StringComparer.Ordinal);
}

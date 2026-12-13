using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Application.Features.Governance;

public sealed record ReportFilterQuery(
    DateTime FromUtc,
    DateTime ToUtc,
    Guid? SiteId = null,
    Guid? SystemId = null,
    Guid? TeamId = null);

public sealed record FreezeExceptionSummaryDto(
    Guid ChangeId,
    string Title,
    string SystemCode,
    string TeamName,
    DateTime? PlannedStartUtc,
    string ExceptionReason);

public sealed record GovernanceReportDto(
    DateTime FromUtc,
    DateTime ToUtc,
    int TotalChanges,
    int StandardCount,
    int NormalCount,
    int EmergencyCount,
    int CompletedOrRolledBackCount,
    int FailedOrIncidentCount,
    double ChangeFailureRatePercent,
    double EmergencyRatioPercent,
    int FreezeExceptionsCount,
    double FeedbackCompletionRatePercent,
    double AverageLeadTimeHours,
    int ClosedMeetingsCount,
    IReadOnlyList<ChangeListItemDto> EmergencyChanges,
    IReadOnlyList<ChangeListItemDto> FailedOrIncidentChanges,
    IReadOnlyList<FreezeExceptionSummaryDto> FreezeExceptions,
    IReadOnlyList<ChangeListItemDto> AllChangesInPeriod);

public interface ICsvAuditExporter
{
    byte[] ExportChangesCsv(IReadOnlyList<ChangeListItemDto> changes);
    byte[] ExportSingleChangeAuditCsv(Guid changeId, string title, IReadOnlyList<AuditEventDto> events);
}

public interface IPdfManagementReportExporter
{
    byte[] ExportManagementReportPdf(GovernanceReportDto report, string generatedBy);
}

/// <summary>
/// Computes executive QM KPIs and audit summaries for upward reporting.
/// </summary>
public sealed class GovernanceReportService
{
    private readonly IAppDbContextFactory _dbFactory;
    private readonly IDateTimeProvider _clock;

    public GovernanceReportService(IAppDbContextFactory dbFactory, IDateTimeProvider clock)
    {
        _dbFactory = dbFactory;
        _clock = clock;
    }

    public async Task<GovernanceReportDto> BuildReportAsync(
        ReportFilterQuery filter,
        CancellationToken ct = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(ct);

        var fromUtc = DateTime.SpecifyKind(filter.FromUtc, DateTimeKind.Utc);
        var toUtc = DateTime.SpecifyKind(filter.ToUtc, DateTimeKind.Utc);

        var query = db.ChangeRequests.AsNoTracking()
            .Include(c => c.SubmittingTeam)
            .Include(c => c.CreatedByUser)
            .Include(c => c.ReferenceLinks)
            .Include(c => c.AffectedSystems).ThenInclude(s => s.ManagedSystem)
            .Include(c => c.AffectedSites).ThenInclude(s => s.Site)
            .Where(c => c.Status != ChangeStatus.Draft && c.Status != ChangeStatus.Canceled)
            .Where(c => (c.PlannedStartUtc ?? c.CreatedAtUtc) >= fromUtc
                && (c.PlannedStartUtc ?? c.CreatedAtUtc) <= toUtc);

        if (filter.TeamId.HasValue)
        {
            query = query.Where(c => c.SubmittingTeamId == filter.TeamId.Value);
        }

        if (filter.SystemId.HasValue)
        {
            var sysId = filter.SystemId.Value;
            query = query.Where(c => c.AffectedSystems.Any(s => s.ManagedSystemId == sysId));
        }

        if (filter.SiteId.HasValue)
        {
            var siteId = filter.SiteId.Value;
            query = query.Where(c => c.AffectedSites.Any(s => s.SiteId == siteId));
        }

        var entities = await query
            .OrderByDescending(c => c.PlannedStartUtc ?? c.CreatedAtUtc)
            .ToListAsync(ct);

        var closedMeetingsCount = await db.CabMeetings.AsNoTracking()
            .CountAsync(m => m.Status == CabMeetingStatus.Closed
                && (m.ClosedAtUtc ?? m.ScheduledAtUtc) >= fromUtc
                && (m.ClosedAtUtc ?? m.ScheduledAtUtc) <= toUtc, ct);

        var total = entities.Count;
        var standardCount = entities.Count(c => c.Category == ChangeCategory.Standard);
        var normalCount = entities.Count(c => c.Category == ChangeCategory.Normal);
        var emergencyEntities = entities.Where(c => c.Category == ChangeCategory.Emergency).ToList();

        var executedEntities = entities
            .Where(c => c.Status is ChangeStatus.Completed or ChangeStatus.RolledBack)
            .ToList();
        var failedEntities = entities
            .Where(c => c.Status == ChangeStatus.RolledBack || c.CausedIncident)
            .ToList();

        var cfr = executedEntities.Count > 0
            ? Math.Round((failedEntities.Count * 100.0) / executedEntities.Count, 1)
            : 0.0;

        var emergencyRatio = total > 0
            ? Math.Round((emergencyEntities.Count * 100.0) / total, 1)
            : 0.0;

        var now = _clock.UtcNow;
        var pastDueChanges = entities
            .Where(c => c.PlannedEndUtc.HasValue && c.PlannedEndUtc.Value < now)
            .ToList();
        var pastDueWithFeedback = pastDueChanges
            .Count(c => c.Status is ChangeStatus.Completed or ChangeStatus.RolledBack);
        var feedbackRate = pastDueChanges.Count > 0
            ? Math.Round((pastDueWithFeedback * 100.0) / pastDueChanges.Count, 1)
            : 100.0;

        var leadTimes = entities
            .Where(c => c.PlannedStartUtc.HasValue)
            .Select(c => Math.Max(0.0, (c.PlannedStartUtc!.Value - c.CreatedAtUtc).TotalHours))
            .ToList();
        var avgLeadTime = leadTimes.Count > 0
            ? Math.Round(leadTimes.Average(), 1)
            : 0.0;

        var freezeExceptions = entities
            .Where(c => !string.IsNullOrWhiteSpace(c.FreezeExceptionReason))
            .Select(c => new FreezeExceptionSummaryDto(
                c.Id,
                c.Title,
                string.Join(", ", c.AffectedSystems.Select(s => s.ManagedSystem?.Code ?? string.Empty).Where(x => x.Length > 0)),
                c.SubmittingTeam?.Name ?? string.Empty,
                c.PlannedStartUtc,
                c.FreezeExceptionReason))
            .ToList();

        return new GovernanceReportDto(
            fromUtc,
            toUtc,
            total,
            standardCount,
            normalCount,
            emergencyEntities.Count,
            executedEntities.Count,
            failedEntities.Count,
            cfr,
            emergencyRatio,
            freezeExceptions.Count,
            feedbackRate,
            avgLeadTime,
            closedMeetingsCount,
            emergencyEntities.Select(ChangeQueryService.MapListItem).ToList(),
            failedEntities.Select(ChangeQueryService.MapListItem).ToList(),
            freezeExceptions,
            entities.Select(ChangeQueryService.MapListItem).ToList());
    }
}

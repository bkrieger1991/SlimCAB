using SlimCAB.Domain.Enums;

namespace SlimCAB.Domain.Services;

public static class CabAgendaSections
{
    public const string PendingOutcomes = "Pending Outcomes";
    public const string EmergencyReviews = "Emergency & Incident Reviews";
    public const string ScheduledChanges = "Scheduled Changes";
    public const string ForInformationOnly = "For Information Only";
}

public sealed record AgendaCandidate(
    Guid ChangeId,
    string TeamName,
    ChangeCategory Category,
    ChangeStatus Status,
    DateTime? PlannedStartUtc,
    DateTime? PlannedEndUtc,
    ImpactLevel ImpactLevel,
    RiskLevel RiskLevel,
    bool NeedsPostReview,
    bool DiscussionRequested,
    bool HasHardFreezeConflict);

public sealed record OrderedAgendaEntry(
    Guid ChangeId,
    string Section,
    int SortOrder);

/// <summary>
/// Structures CAB meeting items into prioritized sections with optional team batching.
/// </summary>
public sealed class CabAgendaBuilder
{
    public IReadOnlyList<OrderedAgendaEntry> Build(
        IReadOnlyCollection<AgendaCandidate> candidates,
        DateTime utcNow,
        bool groupByTeam = false)
    {
        var result = new List<OrderedAgendaEntry>();
        var usedIds = new HashSet<Guid>();
        var sortOrder = 1;

        // 1. Pending Outcomes
        var pendingOutcomes = candidates
            .Where(c => c.Status is ChangeStatus.Approved or ChangeStatus.Scheduled or ChangeStatus.InReview
                && c.PlannedEndUtc.HasValue
                && c.PlannedEndUtc.Value < utcNow)
            .OrderBy(c => c.PlannedEndUtc)
            .ToList();

        foreach (var item in pendingOutcomes)
        {
            if (usedIds.Add(item.ChangeId))
            {
                result.Add(new OrderedAgendaEntry(item.ChangeId, CabAgendaSections.PendingOutcomes, sortOrder++));
            }
        }

        // 2. Emergency & Incident Reviews
        var emergencyReviews = candidates
            .Where(c => !usedIds.Contains(c.ChangeId)
                && (c.NeedsPostReview || c.Category == ChangeCategory.Emergency)
                && c.Status != ChangeStatus.Draft
                && c.Status != ChangeStatus.Canceled)
            .OrderByDescending(c => c.PlannedStartUtc ?? DateTime.MinValue)
            .ToList();

        foreach (var item in emergencyReviews)
        {
            if (usedIds.Add(item.ChangeId))
            {
                result.Add(new OrderedAgendaEntry(item.ChangeId, CabAgendaSections.EmergencyReviews, sortOrder++));
            }
        }

        // 3. Scheduled Normal Changes
        var normalQuery = candidates
            .Where(c => !usedIds.Contains(c.ChangeId)
                && c.Category == ChangeCategory.Normal
                && c.Status is ChangeStatus.Scheduled or ChangeStatus.InReview or ChangeStatus.NeedsClarification);

        var normalItems = groupByTeam
            ? normalQuery
                .OrderBy(c => c.TeamName, StringComparer.OrdinalIgnoreCase)
                .ThenByDescending(c => c.HasHardFreezeConflict)
                .ThenByDescending(c => c.ImpactLevel)
                .ThenByDescending(c => c.RiskLevel)
                .ThenBy(c => c.PlannedStartUtc ?? DateTime.MaxValue)
                .ToList()
            : normalQuery
                .OrderByDescending(c => c.HasHardFreezeConflict)
                .ThenByDescending(c => c.ImpactLevel)
                .ThenByDescending(c => c.RiskLevel)
                .ThenBy(c => c.PlannedStartUtc ?? DateTime.MaxValue)
                .ToList();

        foreach (var item in normalItems)
        {
            if (usedIds.Add(item.ChangeId))
            {
                result.Add(new OrderedAgendaEntry(item.ChangeId, CabAgendaSections.ScheduledChanges, sortOrder++));
            }
        }

        // 4. For Information Only (Standard changes)
        var standardItems = candidates
            .Where(c => !usedIds.Contains(c.ChangeId)
                && c.Category == ChangeCategory.Standard
                && c.Status is ChangeStatus.Scheduled or ChangeStatus.InReview)
            .OrderByDescending(c => c.DiscussionRequested)
            .ThenBy(c => c.TeamName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.PlannedStartUtc ?? DateTime.MaxValue)
            .ToList();

        foreach (var item in standardItems)
        {
            if (usedIds.Add(item.ChangeId))
            {
                result.Add(new OrderedAgendaEntry(item.ChangeId, CabAgendaSections.ForInformationOnly, sortOrder++));
            }
        }

        return result;
    }
}

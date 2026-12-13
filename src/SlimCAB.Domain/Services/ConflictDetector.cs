using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Domain.Services;

public enum ConflictKind
{
    SameSystemOverlap = 0,
    RelatedSystemOverlap = 1,
    FreezeWindow = 2
}

public sealed record DetectedConflict(
    ConflictKind Kind,
    string Title,
    string Description,
    bool IsHardFreeze,
    Guid? ConflictingChangeId = null,
    Guid? FreezeWindowId = null);

public sealed record ConflictCandidateChange(
    Guid Id,
    string Title,
    string TeamName,
    IReadOnlyList<Guid> AffectedSystemIds,
    IReadOnlyList<string> AffectedSystemCodes,
    DateTime PlannedStartUtc,
    DateTime PlannedEndUtc,
    ChangeStatus Status);

/// <summary>
/// Detects overlapping changes across any affected or dependent system as well as active freeze windows.
/// </summary>
public sealed class ConflictDetector
{
    private readonly DependencyGraphResolver _graphResolver;

    public ConflictDetector(DependencyGraphResolver graphResolver)
    {
        _graphResolver = graphResolver;
    }

    public static bool WindowsOverlap(DateTime startA, DateTime endA, DateTime startB, DateTime endB)
        => startA < endB && startB < endA;

    public IReadOnlyList<DetectedConflict> Detect(
        Guid? selfChangeId,
        IReadOnlyCollection<Guid> affectedSystemIds,
        IReadOnlyCollection<Guid> affectedSiteIds,
        DateTime plannedStartUtc,
        DateTime plannedEndUtc,
        IReadOnlyCollection<ConflictCandidateChange> otherChanges,
        IReadOnlyCollection<SystemDependency> dependencies,
        IReadOnlyDictionary<Guid, string> systemCodeLookup,
        IReadOnlyCollection<FreezeWindow> freezeWindows)
    {
        if (plannedEndUtc <= plannedStartUtc || affectedSystemIds.Count == 0)
        {
            return [];
        }

        var conflicts = new List<DetectedConflict>();
        var targetSystemIds = affectedSystemIds.Where(id => id != Guid.Empty).ToHashSet();
        if (targetSystemIds.Count == 0)
        {
            return [];
        }

        var relatedIds = new HashSet<Guid>();
        foreach (var sysId in targetSystemIds)
        {
            var nodes = _graphResolver.ResolveRelatedSystems(sysId, dependencies, systemCodeLookup, maxHops: 1);
            foreach (var node in nodes)
            {
                if (!targetSystemIds.Contains(node.SystemId))
                {
                    relatedIds.Add(node.SystemId);
                }
            }
        }

        foreach (var candidate in otherChanges)
        {
            if (selfChangeId.HasValue && candidate.Id == selfChangeId.Value)
            {
                continue;
            }

            if (candidate.Status is ChangeStatus.Draft or ChangeStatus.Canceled or ChangeStatus.Deferred)
            {
                continue;
            }

            if (!WindowsOverlap(plannedStartUtc, plannedEndUtc, candidate.PlannedStartUtc, candidate.PlannedEndUtc))
            {
                continue;
            }

            var candidateSystems = candidate.AffectedSystemIds.ToHashSet();
            var directOverlapIds = targetSystemIds.Intersect(candidateSystems).ToList();

            if (directOverlapIds.Count > 0)
            {
                var overlapCodes = string.Join(", ", directOverlapIds.Select(id => ResolveCode(id, systemCodeLookup)));
                conflicts.Add(new DetectedConflict(
                    ConflictKind.SameSystemOverlap,
                    $"Overlap on {overlapCodes}",
                    $"Overlap detected: {overlapCodes} has \"{candidate.Title}\" ({candidate.TeamName}) from {candidate.PlannedStartUtc:HH:mm} to {candidate.PlannedEndUtc:HH:mm} UTC.",
                    IsHardFreeze: false,
                    ConflictingChangeId: candidate.Id));
            }
            else
            {
                var relatedOverlapIds = relatedIds.Intersect(candidateSystems).ToList();
                if (relatedOverlapIds.Count > 0)
                {
                    var relatedCodes = string.Join(", ", relatedOverlapIds.Select(id => ResolveCode(id, systemCodeLookup)));
                    conflicts.Add(new DetectedConflict(
                        ConflictKind.RelatedSystemOverlap,
                        $"Related system {relatedCodes}",
                        $"Related system {relatedCodes} has \"{candidate.Title}\" ({candidate.TeamName}) in the same time window.",
                        IsHardFreeze: false,
                        ConflictingChangeId: candidate.Id));
                }
            }
        }

        foreach (var freeze in freezeWindows.Where(f => f.IsActive))
        {
            if (!WindowsOverlap(plannedStartUtc, plannedEndUtc, freeze.StartUtc, freeze.EndUtc))
            {
                continue;
            }

            var applies = freeze.AppliesToAllSystems
                || freeze.TargetSystems.Any(ts => targetSystemIds.Contains(ts.ManagedSystemId))
                || freeze.TargetSites.Any(ts => affectedSiteIds.Contains(ts.SiteId));

            if (!applies)
            {
                continue;
            }

            var severityLabel = freeze.Severity == FreezeSeverity.HardFreeze ? "Hard Freeze" : "Soft Warning";
            conflicts.Add(new DetectedConflict(
                ConflictKind.FreezeWindow,
                $"{freeze.Title} ({severityLabel})",
                $"Overlaps with freeze window \"{freeze.Title}\" ({freeze.StartUtc:yyyy-MM-dd HH:mm} - {freeze.EndUtc:yyyy-MM-dd HH:mm} UTC): {freeze.Reason}",
                IsHardFreeze: freeze.Severity == FreezeSeverity.HardFreeze,
                FreezeWindowId: freeze.Id));
        }

        return conflicts;
    }

    private static string ResolveCode(Guid id, IReadOnlyDictionary<Guid, string> lookup)
        => lookup.TryGetValue(id, out var code) && !string.IsNullOrWhiteSpace(code)
            ? code
            : id.ToString()[..8];
}

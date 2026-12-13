using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Domain.Services;

public enum RelatedSystemDirection
{
    Upstream = 0,
    Downstream = 1
}

public sealed record RelatedSystemNode(
    Guid SystemId,
    int Hops,
    RelatedSystemDirection Direction,
    string PathDisplay);

/// <summary>
/// Traverses directed system dependencies safely with cycle protection.
/// </summary>
public sealed class DependencyGraphResolver
{
    public IReadOnlyList<RelatedSystemNode> ResolveRelatedSystems(
        Guid rootSystemId,
        IReadOnlyCollection<SystemDependency> dependencies,
        IReadOnlyDictionary<Guid, string> systemCodeLookup,
        int maxHops = 2)
    {
        if (maxHops < 1 || dependencies.Count == 0)
        {
            return [];
        }

        var results = new List<RelatedSystemNode>();
        var visited = new HashSet<Guid> { rootSystemId };
        var queue = new Queue<(Guid SystemId, int Hop, RelatedSystemDirection? Direction, string Path)>();
        var rootLabel = GetLabel(rootSystemId, systemCodeLookup);
        queue.Enqueue((rootSystemId, 0, null, rootLabel));

        while (queue.Count > 0)
        {
            var (currentId, hop, currentDir, path) = queue.Dequeue();
            if (hop >= maxHops)
            {
                continue;
            }

            foreach (var edge in dependencies)
            {
                Guid neighborId;
                RelatedSystemDirection edgeDir;

                if (edge.SourceSystemId == currentId)
                {
                    neighborId = edge.TargetSystemId;
                    edgeDir = edge.DependencyType == DependencyType.DependsOn
                        ? RelatedSystemDirection.Upstream
                        : RelatedSystemDirection.Downstream;
                }
                else if (edge.TargetSystemId == currentId)
                {
                    neighborId = edge.SourceSystemId;
                    edgeDir = edge.DependencyType == DependencyType.DependsOn
                        ? RelatedSystemDirection.Downstream
                        : RelatedSystemDirection.Upstream;
                }
                else
                {
                    continue;
                }

                if (!visited.Add(neighborId))
                {
                    continue;
                }

                var nextHop = hop + 1;
                var effectiveDir = currentDir ?? edgeDir;
                var nextLabel = GetLabel(neighborId, systemCodeLookup);
                var nextPath = $"{path} -> {nextLabel}";

                results.Add(new RelatedSystemNode(neighborId, nextHop, effectiveDir, nextPath));
                queue.Enqueue((neighborId, nextHop, effectiveDir, nextPath));
            }
        }

        return results;
    }

    public bool WouldCreateCycle(
        Guid sourceSystemId,
        Guid targetSystemId,
        IReadOnlyCollection<SystemDependency> existingDependencies)
    {
        if (sourceSystemId == targetSystemId)
        {
            return true;
        }

        var visited = new HashSet<Guid> { targetSystemId };
        var queue = new Queue<Guid>();
        queue.Enqueue(targetSystemId);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var edge in existingDependencies)
            {
                if (edge.SourceSystemId != current)
                {
                    continue;
                }

                if (edge.TargetSystemId == sourceSystemId)
                {
                    return true;
                }

                if (visited.Add(edge.TargetSystemId))
                {
                    queue.Enqueue(edge.TargetSystemId);
                }
            }
        }

        return false;
    }

    private static string GetLabel(Guid id, IReadOnlyDictionary<Guid, string> lookup)
        => lookup.TryGetValue(id, out var code) && !string.IsNullOrWhiteSpace(code)
            ? code
            : id.ToString()[..8];
}

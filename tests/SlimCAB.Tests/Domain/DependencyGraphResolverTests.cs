using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;

namespace SlimCAB.Tests.Domain;

public class DependencyGraphResolverTests
{
    private readonly DependencyGraphResolver _resolver = new();

    [Fact]
    public void ResolveRelatedSystems_TraversesUpToTwoHops_AndPreventsCycles()
    {
        var erp = Guid.NewGuid();
        var edi = Guid.NewGuid();
        var mes = Guid.NewGuid();
        var wms = Guid.NewGuid();

        var names = new Dictionary<Guid, string>
        {
            [erp] = "ERP",
            [edi] = "EDI",
            [mes] = "MES",
            [wms] = "WMS"
        };

        var deps = new List<SystemDependency>
        {
            new() { SourceSystemId = mes, TargetSystemId = edi, DependencyType = DependencyType.DependsOn },
            new() { SourceSystemId = edi, TargetSystemId = erp, DependencyType = DependencyType.DependsOn },
            // Cycle back to MES
            new() { SourceSystemId = erp, TargetSystemId = mes, DependencyType = DependencyType.Impacts },
            // 3rd hop from MES should not appear when maxHops = 2 (unless directly connected)
            new() { SourceSystemId = erp, TargetSystemId = wms, DependencyType = DependencyType.DependsOn }
        };

        var twoHop = _resolver.ResolveRelatedSystems(mes, deps, names, maxHops: 2);

        Assert.Contains(twoHop, x => x.SystemId == edi && x.Hops == 1 && x.Direction == RelatedSystemDirection.Upstream);
        Assert.Contains(twoHop, x => x.SystemId == erp && x.Hops == 1);
        Assert.DoesNotContain(twoHop, x => x.SystemId == mes);
    }

    [Fact]
    public void ResolveRelatedSystems_RespectsMaxHopsOne()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();

        var names = new Dictionary<Guid, string> { [a] = "A", [b] = "B", [c] = "C" };
        var deps = new List<SystemDependency>
        {
            new() { SourceSystemId = a, TargetSystemId = b, DependencyType = DependencyType.DependsOn },
            new() { SourceSystemId = b, TargetSystemId = c, DependencyType = DependencyType.DependsOn }
        };

        var oneHop = _resolver.ResolveRelatedSystems(a, deps, names, maxHops: 1);

        Assert.Single(oneHop);
        Assert.Equal(b, oneHop[0].SystemId);
        Assert.Equal("A -> B", oneHop[0].PathDisplay);
    }

    [Fact]
    public void WouldCreateCycle_DetectsDirectAndIndirectCycles()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();

        var existing = new List<SystemDependency>
        {
            new() { SourceSystemId = a, TargetSystemId = b },
            new() { SourceSystemId = b, TargetSystemId = c }
        };

        Assert.True(_resolver.WouldCreateCycle(a, a, existing));
        Assert.True(_resolver.WouldCreateCycle(c, a, existing));
        Assert.False(_resolver.WouldCreateCycle(a, c, existing));
    }
}

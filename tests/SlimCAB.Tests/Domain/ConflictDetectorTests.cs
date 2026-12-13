using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;

namespace SlimCAB.Tests.Domain;

public class ConflictDetectorTests
{
    private readonly ConflictDetector _detector = new(new DependencyGraphResolver());

    [Fact]
    public void WindowsOverlap_TreatsAdjacentWindowsAsNonOverlapping()
    {
        var t1 = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
        var t2 = new DateTime(2026, 12, 15, 11, 0, 0, DateTimeKind.Utc);
        var t3 = new DateTime(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);

        Assert.False(ConflictDetector.WindowsOverlap(t1, t2, t2, t3));
        Assert.True(ConflictDetector.WindowsOverlap(t1, t2.AddMinutes(1), t2, t3));
    }

    [Fact]
    public void Detect_FindsSameSystemRelatedSystemAndScopedHardFreeze()
    {
        var erp = Guid.NewGuid();
        var edi = Guid.NewGuid();
        var site1 = Guid.NewGuid();
        var start = new DateTime(2026, 12, 16, 6, 0, 0, DateTimeKind.Utc);
        var end = start.AddHours(1);

        var otherChanges = new List<ConflictCandidateChange>
        {
            new(Guid.NewGuid(), "ERP Patch", "ERP Team", erp, "ERP", [], start.AddMinutes(15), end, ChangeStatus.Approved),
            new(Guid.NewGuid(), "EDI Restart", "EDI Team", edi, "EDI", [], start, end, ChangeStatus.Scheduled),
            new(Guid.NewGuid(), "Draft Ignored", "ERP Team", erp, "ERP", [], start, end, ChangeStatus.Draft)
        };

        var deps = new List<SystemDependency>
        {
            new() { SourceSystemId = erp, TargetSystemId = edi, DependencyType = DependencyType.DependsOn }
        };

        var freezes = new List<FreezeWindow>
        {
            new()
            {
                Id = Guid.NewGuid(),
                Title = "Year-End Freeze",
                Reason = "Financial closing",
                StartUtc = start.AddHours(-1),
                EndUtc = end.AddHours(1),
                Severity = FreezeSeverity.HardFreeze,
                AppliesToAllSystems = false,
                IsActive = true,
                TargetSites = [new FreezeWindowSite { SiteId = site1 }]
            }
        };

        var conflicts = _detector.Detect(
            selfChangeId: null,
            primarySystemId: erp,
            secondarySystemIds: [],
            affectedSiteIds: [site1],
            plannedStartUtc: start,
            plannedEndUtc: end,
            otherChanges: otherChanges,
            dependencies: deps,
            systemCodeLookup: new Dictionary<Guid, string> { [erp] = "ERP", [edi] = "EDI" },
            freezeWindows: freezes);

        Assert.Contains(conflicts, c => c.Kind == ConflictKind.SameSystemOverlap);
        Assert.Contains(conflicts, c => c.Kind == ConflictKind.RelatedSystemOverlap);
        Assert.Contains(conflicts, c => c.Kind == ConflictKind.FreezeWindow && c.IsHardFreeze);
        Assert.Equal(3, conflicts.Count);
    }
}

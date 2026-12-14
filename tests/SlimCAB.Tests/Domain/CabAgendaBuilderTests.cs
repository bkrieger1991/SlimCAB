using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;

namespace SlimCAB.Tests.Domain;

public class CabAgendaBuilderTests
{
    private readonly CabAgendaBuilder _builder = new();

    [Fact]
    public void Build_OrdersSectionsCorrectly_AndSupportsTeamBatching()
    {
        var now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);

        var overdue = new AgendaCandidate(Guid.NewGuid(), "ERP", ChangeCategory.Normal, ChangeStatus.Approved,
            now.AddHours(-3), now.AddHours(-1), ImpactLevel.None, RiskLevel.Low, false, false, false);
        var emergency = new AgendaCandidate(Guid.NewGuid(), "MES", ChangeCategory.Emergency, ChangeStatus.Completed,
            now.AddHours(-5), now.AddHours(-4), ImpactLevel.BriefInterruption, RiskLevel.High, true, false, false);
        var normalLow = new AgendaCandidate(Guid.NewGuid(), "Alpha", ChangeCategory.Normal, ChangeStatus.Scheduled,
            now.AddHours(2), now.AddHours(3), ImpactLevel.None, RiskLevel.Low, false, false, false);
        var normalFreeze = new AgendaCandidate(Guid.NewGuid(), "Zulu", ChangeCategory.Normal, ChangeStatus.Scheduled,
            now.AddHours(4), now.AddHours(5), ImpactLevel.MaintenanceWindow, RiskLevel.High, false, false, true);
        var standardFlagged = new AgendaCandidate(Guid.NewGuid(), "WMS", ChangeCategory.Standard, ChangeStatus.Scheduled,
            now.AddHours(6), now.AddHours(7), ImpactLevel.None, RiskLevel.Low, false, true, false);
        var standardPlain = new AgendaCandidate(Guid.NewGuid(), "Alpha", ChangeCategory.Standard, ChangeStatus.Scheduled,
            now.AddHours(5), now.AddHours(6), ImpactLevel.None, RiskLevel.Low, false, false, false);

        var list = new[] { standardPlain, normalLow, overdue, standardFlagged, normalFreeze, emergency };

        var riskSorted = _builder.Build(list, now, groupByTeam: false);
        Assert.Equal(overdue.ChangeId, riskSorted[0].ChangeId);
        Assert.Equal(CabAgendaSections.PendingOutcomes, riskSorted[0].Section);
        Assert.Equal(emergency.ChangeId, riskSorted[1].ChangeId);
        Assert.Equal(CabAgendaSections.EmergencyReviews, riskSorted[1].Section);
        Assert.Equal(normalFreeze.ChangeId, riskSorted[2].ChangeId);
        Assert.Equal(normalLow.ChangeId, riskSorted[3].ChangeId);
        Assert.Equal(standardFlagged.ChangeId, riskSorted[4].ChangeId);
        Assert.Equal(standardPlain.ChangeId, riskSorted[5].ChangeId);

        var teamBatched = _builder.Build(list, now, groupByTeam: true);
        Assert.Equal(normalLow.ChangeId, teamBatched[2].ChangeId); // Alpha before Zulu
        Assert.Equal(normalFreeze.ChangeId, teamBatched[3].ChangeId);
    }

    [Fact]
    public void Build_IncludesDatelessTbdChangesForReview_AfterDatedItemsInSamePriority()
    {
        var now = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);

        var normalDated = new AgendaCandidate(Guid.NewGuid(), "ERP", ChangeCategory.Normal, ChangeStatus.Scheduled,
            now.AddDays(1), now.AddDays(1).AddHours(1), ImpactLevel.None, RiskLevel.Low, false, false, false);
        var normalTbd = new AgendaCandidate(Guid.NewGuid(), "MES", ChangeCategory.Normal, ChangeStatus.Scheduled,
            null, null, ImpactLevel.None, RiskLevel.Low, false, false, false);
        var standardTbd = new AgendaCandidate(Guid.NewGuid(), "WMS", ChangeCategory.Standard, ChangeStatus.Scheduled,
            null, null, ImpactLevel.None, RiskLevel.Low, false, false, false);
        var emergencyTbd = new AgendaCandidate(Guid.NewGuid(), "INF", ChangeCategory.Emergency, ChangeStatus.Scheduled,
            null, null, ImpactLevel.BriefInterruption, RiskLevel.High, true, false, false);

        var ordered = _builder.Build([standardTbd, normalTbd, normalDated, emergencyTbd], now, groupByTeam: false);

        Assert.Equal(4, ordered.Count);
        Assert.Equal(emergencyTbd.ChangeId, ordered[0].ChangeId);
        Assert.Equal(normalDated.ChangeId, ordered[1].ChangeId);
        Assert.Equal(normalTbd.ChangeId, ordered[2].ChangeId);
        Assert.Equal(standardTbd.ChangeId, ordered[3].ChangeId);
    }
}

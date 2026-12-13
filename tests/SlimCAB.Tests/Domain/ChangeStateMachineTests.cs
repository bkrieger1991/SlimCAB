using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;

namespace SlimCAB.Tests.Domain;

public class ChangeStateMachineTests
{
    private readonly ChangeStateMachine _sm = new();

    [Fact]
    public void CanTransition_EnforcesAllowedLifecyclePaths()
    {
        Assert.True(_sm.CanTransition(ChangeStatus.Draft, ChangeStatus.Scheduled));
        Assert.True(_sm.CanTransition(ChangeStatus.Scheduled, ChangeStatus.Approved));
        Assert.True(_sm.CanTransition(ChangeStatus.InReview, ChangeStatus.NeedsClarification));
        Assert.True(_sm.CanTransition(ChangeStatus.Approved, ChangeStatus.Completed));
        Assert.False(_sm.CanTransition(ChangeStatus.Completed, ChangeStatus.Scheduled));
        Assert.False(_sm.CanTransition(ChangeStatus.Draft, ChangeStatus.Approved));
    }

    [Fact]
    public void Validate_AllowsMinimalFieldsForDraft()
    {
        var input = new ChangeValidationInput(
            Title: "WIP database index",
            Summary: "",
            PrimarySystemId: Guid.NewGuid(),
            Category: ChangeCategory.Normal,
            IsDraft: true,
            PlannedStartUtc: null,
            PlannedEndUtc: null,
            ImpactLevel: ImpactLevel.None,
            DowntimeMinutes: 0,
            RiskLevel: RiskLevel.Low,
            RollbackCapability: RollbackCapability.AutomatedOrSimple,
            RollbackNotes: "",
            FreezeExceptionReason: "");

        var result = _sm.Validate(input, SystemCriticality.Medium, hasHardFreezeConflict: false);
        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_EnforcesRollbackAndFreezeException_WhenScheduledUnderRiskOrFreeze()
    {
        var now = DateTime.UtcNow;
        var input = new ChangeValidationInput(
            Title: "Schema migration",
            Summary: "Add new index",
            PrimarySystemId: Guid.NewGuid(),
            Category: ChangeCategory.Normal,
            IsDraft: false,
            PlannedStartUtc: now.AddHours(1),
            PlannedEndUtc: now.AddHours(2),
            ImpactLevel: ImpactLevel.MaintenanceWindow,
            DowntimeMinutes: 0,
            RiskLevel: RiskLevel.High,
            RollbackCapability: RollbackCapability.NoDirectRollback,
            RollbackNotes: "",
            FreezeExceptionReason: "");

        var result = _sm.Validate(input, SystemCriticality.High, hasHardFreezeConflict: true);

        Assert.False(result.IsValid);
        Assert.Equal(3, result.Errors.Count);
    }
}

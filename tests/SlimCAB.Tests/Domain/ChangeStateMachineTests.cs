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
    public void Validate_AllowsMinimalFieldsForDraft_AndRequiresAtLeastOneSystem()
    {
        var validDraft = new ChangeValidationInput(
            Title: "WIP database index",
            Summary: "",
            AffectedSystemIds: [Guid.NewGuid(), Guid.NewGuid()],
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

        Assert.True(_sm.Validate(validDraft, SystemCriticality.Medium, hasHardFreezeConflict: false).IsValid);

        var noSystemDraft = validDraft with { AffectedSystemIds = [] };
        var result = _sm.Validate(noSystemDraft, SystemCriticality.Medium, hasHardFreezeConflict: false);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("At least one affected system", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validate_EnforcesRollbackAndFreezeException_WhenScheduledUnderCriticalSystemOrFreeze()
    {
        var now = DateTime.UtcNow;
        var input = new ChangeValidationInput(
            Title: "Multi-service schema migration",
            Summary: "Add new index across billing and orders",
            AffectedSystemIds: [Guid.NewGuid(), Guid.NewGuid()],
            Category: ChangeCategory.Normal,
            IsDraft: false,
            PlannedStartUtc: now.AddHours(1),
            PlannedEndUtc: now.AddHours(2),
            ImpactLevel: ImpactLevel.MaintenanceWindow,
            DowntimeMinutes: 0,
            RiskLevel: RiskLevel.Low,
            RollbackCapability: RollbackCapability.AutomatedOrSimple,
            RollbackNotes: "",
            FreezeExceptionReason: "");

        // Even with Low risk, highestSystemCriticality == Critical enforces rollback notes.
        var result = _sm.Validate(input, SystemCriticality.Critical, hasHardFreezeConflict: true);

        Assert.False(result.IsValid);
        Assert.Equal(3, result.Errors.Count);
    }

    [Fact]
    public void Validate_RespectsDateOptional_AndStillRejectsPartialOrInvertedWindows()
    {
        var tbdInput = new ChangeValidationInput(
            Title: "API contract update",
            Summary: "Prepare endpoint before target window is finalized",
            AffectedSystemIds: [Guid.NewGuid()],
            Category: ChangeCategory.Normal,
            IsDraft: false,
            PlannedStartUtc: null,
            PlannedEndUtc: null,
            ImpactLevel: ImpactLevel.None,
            DowntimeMinutes: 0,
            RiskLevel: RiskLevel.Low,
            RollbackCapability: RollbackCapability.AutomatedOrSimple,
            RollbackNotes: "",
            FreezeExceptionReason: "");

        Assert.False(_sm.Validate(tbdInput, SystemCriticality.Medium, hasHardFreezeConflict: false, dateOptional: false).IsValid);
        Assert.True(_sm.Validate(tbdInput, SystemCriticality.Medium, hasHardFreezeConflict: false, dateOptional: true).IsValid);

        var partialWindow = tbdInput with { PlannedStartUtc = DateTime.UtcNow.AddDays(1), PlannedEndUtc = null };
        Assert.False(_sm.Validate(partialWindow, SystemCriticality.Medium, hasHardFreezeConflict: false, dateOptional: true).IsValid);

        var now = DateTime.UtcNow;
        var invertedWindow = tbdInput with { PlannedStartUtc = now.AddHours(3), PlannedEndUtc = now.AddHours(1) };
        Assert.False(_sm.Validate(invertedWindow, SystemCriticality.Medium, hasHardFreezeConflict: false, dateOptional: true).IsValid);
    }
}

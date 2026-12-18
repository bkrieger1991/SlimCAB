using SlimCAB.Domain.Enums;

namespace SlimCAB.Domain.Services;

public sealed record ChangeValidationInput(
    string Title,
    string Summary,
    IReadOnlyCollection<Guid> AffectedSystemIds,
    ChangeCategory Category,
    bool IsDraft,
    DateTime? PlannedStartUtc,
    DateTime? PlannedEndUtc,
    ImpactLevel ImpactLevel,
    int DowntimeMinutes,
    RiskLevel RiskLevel,
    RollbackCapability RollbackCapability,
    string RollbackNotes,
    string FreezeExceptionReason);

public sealed record ChangeValidationResult(bool IsValid, IReadOnlyList<string> Errors)
{
    public static ChangeValidationResult Success() => new(true, []);
    public static ChangeValidationResult Failure(params string[] errors) => new(false, errors);
}

/// <summary>
/// Enforces allowed change lifecycle transitions and progressive governance field requirements.
/// </summary>
public sealed class ChangeStateMachine
{
    private static readonly Dictionary<ChangeStatus, HashSet<ChangeStatus>> AllowedTransitions = new()
    {
        [ChangeStatus.Draft] = [ChangeStatus.Scheduled, ChangeStatus.Canceled],
        [ChangeStatus.Scheduled] = [ChangeStatus.Draft, ChangeStatus.InReview, ChangeStatus.Approved, ChangeStatus.NeedsClarification, ChangeStatus.Deferred, ChangeStatus.Canceled, ChangeStatus.Completed, ChangeStatus.RolledBack],
        [ChangeStatus.InReview] = [ChangeStatus.Approved, ChangeStatus.NeedsClarification, ChangeStatus.Deferred, ChangeStatus.Canceled],
        [ChangeStatus.NeedsClarification] = [ChangeStatus.Scheduled, ChangeStatus.InReview, ChangeStatus.Approved, ChangeStatus.Deferred, ChangeStatus.Canceled],
        [ChangeStatus.Approved] = [ChangeStatus.Completed, ChangeStatus.RolledBack, ChangeStatus.Deferred, ChangeStatus.Scheduled, ChangeStatus.Canceled],
        [ChangeStatus.Deferred] = [ChangeStatus.Draft, ChangeStatus.Scheduled, ChangeStatus.Canceled],
        [ChangeStatus.Completed] = [],
        [ChangeStatus.RolledBack] = [],
        [ChangeStatus.Canceled] = []
    };

    public bool CanTransition(ChangeStatus from, ChangeStatus to)
    {
        if (from == to)
        {
            return true;
        }

        return AllowedTransitions.TryGetValue(from, out var targets) && targets.Contains(to);
    }

    public bool CanTransition(ChangeStatus from, ChangeStatus to, ChangeCategory category)
    {
        if (from == to)
        {
            return true;
        }

        if (to is ChangeStatus.Completed or ChangeStatus.RolledBack)
        {
            return category == ChangeCategory.Standard
                ? from is ChangeStatus.Approved or ChangeStatus.Scheduled
                : from == ChangeStatus.Approved;
        }

        return CanTransition(from, to);
    }

    public bool RequiresExtendedDetails(
        ChangeCategory category,
        ImpactLevel impact,
        RiskLevel risk,
        SystemCriticality highestSystemCriticality,
        bool hasHardFreezeConflict)
        => impact != ImpactLevel.None
        || risk == RiskLevel.High
        || category == ChangeCategory.Emergency
        || highestSystemCriticality == SystemCriticality.Critical
        || hasHardFreezeConflict;

    public ChangeValidationResult Validate(
        ChangeValidationInput input,
        SystemCriticality highestSystemCriticality,
        bool hasHardFreezeConflict,
        bool dateOptional = false,
        bool allowUnassignedSystemsInDraft = false)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(input.Title))
        {
            errors.Add("Title is required.");
        }

        if (!(input.IsDraft && allowUnassignedSystemsInDraft)
            && (input.AffectedSystemIds.Count == 0 || input.AffectedSystemIds.All(id => id == Guid.Empty)))
        {
            errors.Add("At least one affected system is required.");
        }

        if (!input.IsDraft)
        {
            if (string.IsNullOrWhiteSpace(input.Summary))
            {
                errors.Add("Summary is required for scheduled changes.");
            }

            if (input.PlannedStartUtc.HasValue || input.PlannedEndUtc.HasValue)
            {
                if (!input.PlannedStartUtc.HasValue || !input.PlannedEndUtc.HasValue)
                {
                    errors.Add("Both planned start and end times are required when a date is specified.");
                }
                else if (input.PlannedEndUtc.Value <= input.PlannedStartUtc.Value)
                {
                    errors.Add("Planned end time must be after planned start time.");
                }
            }
            else if (!dateOptional)
            {
                errors.Add("Planned start and end times are required for scheduled changes.");
            }

            if (input.ImpactLevel != ImpactLevel.None && input.DowntimeMinutes <= 0)
            {
                errors.Add("Estimated downtime minutes must be greater than zero when impact is selected.");
            }

            if ((input.RiskLevel == RiskLevel.High
                || input.ImpactLevel == ImpactLevel.MaintenanceWindow
                || input.RollbackCapability == RollbackCapability.NoDirectRollback
                || highestSystemCriticality == SystemCriticality.Critical)
                && string.IsNullOrWhiteSpace(input.RollbackNotes))
            {
                errors.Add("Rollback plan notes are required for high-risk, maintenance-window, critical-system, or non-reversible changes.");
            }

            if (hasHardFreezeConflict && string.IsNullOrWhiteSpace(input.FreezeExceptionReason))
            {
                errors.Add("This time window falls within a freeze period. Enter an exception reason to continue.");
            }
        }

        return errors.Count == 0
            ? ChangeValidationResult.Success()
            : new ChangeValidationResult(false, errors);
    }
}

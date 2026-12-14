namespace SlimCAB.Application.Common;

public enum ChangeDateMode
{
    DateTimeRange = 0,
    DateOnly = 1
}

/// <summary>
/// Controls change date granularity and optionality across entry forms and displays.
/// </summary>
public sealed class ChangeSchedulingOptions
{
    public const string SectionName = "ChangeScheduling";

    public ChangeDateMode DateMode { get; set; } = ChangeDateMode.DateTimeRange;
    public bool DateOptional { get; set; }
}

/// <summary>
/// Formats planned change dates and full-day/TBD windows consistently across UI and minutes.
/// </summary>
public static class ChangeDateFormatter
{
    public static bool IsFullDayWindow(DateTime? startUtc, DateTime? endUtc)
        => startUtc.HasValue
        && endUtc.HasValue
        && startUtc.Value.TimeOfDay == TimeSpan.Zero
        && endUtc.Value == startUtc.Value.AddDays(1);

    public static string FormatWindow(DateTime? startUtc, DateTime? endUtc, ChangeDateMode mode)
    {
        if (!startUtc.HasValue)
        {
            return "TBD";
        }

        if (mode == ChangeDateMode.DateOnly || IsFullDayWindow(startUtc, endUtc))
        {
            return startUtc.Value.ToString("yyyy-MM-dd");
        }

        return endUtc.HasValue
            ? $"{startUtc.Value:yyyy-MM-dd HH:mm} - {endUtc.Value:HH:mm} UTC"
            : $"{startUtc.Value:yyyy-MM-dd HH:mm} UTC";
    }
}

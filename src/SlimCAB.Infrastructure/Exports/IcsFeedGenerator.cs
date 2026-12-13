using System.Text;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Infrastructure.Exports;

/// <summary>
/// Generates RFC 5545 compliant iCalendar (.ics) feeds for scheduled IT changes.
/// </summary>
public sealed class IcsFeedGenerator : IIcsFeedGenerator
{
    public string Generate(IReadOnlyList<ChangeListItemDto> changes, string calendarName = "SlimCAB Change Schedule")
    {
        var sb = new StringBuilder();
        AppendLine(sb, "BEGIN:VCALENDAR");
        AppendLine(sb, "VERSION:2.0");
        AppendLine(sb, "PRODID:-//SlimCAB//Change Coordination//EN");
        AppendLine(sb, "CALSCALE:GREGORIAN");
        AppendLine(sb, "METHOD:PUBLISH");
        AppendLine(sb, $"X-WR-CALNAME:{EscapeText(calendarName)}");

        var stamp = DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'");

        foreach (var c in changes)
        {
            if (!c.PlannedStartUtc.HasValue || !c.PlannedEndUtc.HasValue)
            {
                continue;
            }

            AppendLine(sb, "BEGIN:VEVENT");
            AppendLine(sb, $"UID:{c.Id:D}@slimcab");
            AppendLine(sb, $"DTSTAMP:{stamp}");
            AppendLine(sb, $"DTSTART:{c.PlannedStartUtc.Value.ToUniversalTime():yyyyMMdd'T'HHmmss'Z'}");
            AppendLine(sb, $"DTEND:{c.PlannedEndUtc.Value.ToUniversalTime():yyyyMMdd'T'HHmmss'Z'}");
            AppendLine(sb, $"SUMMARY:{EscapeText($"[{c.PrimarySystemCode}] {c.Title}")}");

            var descParts = new List<string>
            {
                $"Team: {c.SubmittingTeamName}",
                $"System: {c.PrimarySystemCode} - {c.PrimarySystemName}",
                $"Category: {c.Category}",
                $"Impact: {c.ImpactLevel}" + (c.DowntimeMinutes > 0 ? $" ({c.DowntimeMinutes} min)" : string.Empty),
                $"Status: {c.Status}"
            };
            if (!string.IsNullOrWhiteSpace(c.Summary))
            {
                descParts.Add($"Summary: {c.Summary}");
            }
            if (c.ReferenceLinks.Count > 0)
            {
                descParts.Add("Links: " + string.Join(", ", c.ReferenceLinks.Select(l => l.Url)));
            }

            AppendLine(sb, $"DESCRIPTION:{EscapeText(string.Join("\n", descParts))}");
            AppendLine(sb, $"STATUS:{MapIcsStatus(c.Status)}");
            AppendLine(sb, "END:VEVENT");
        }

        AppendLine(sb, "END:VCALENDAR");
        return sb.ToString();
    }

    public static string EscapeText(string value)
        => value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace(";", "\\;", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal)
            .Replace("\r\n", "\\n", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);

    private static string MapIcsStatus(ChangeStatus status) => status switch
    {
        ChangeStatus.Canceled => "CANCELLED",
        ChangeStatus.Approved or ChangeStatus.Completed => "CONFIRMED",
        _ => "TENTATIVE"
    };

    private static void AppendLine(StringBuilder sb, string line)
    {
        // RFC 5545 limits content lines to 75 octets; fold cleanly with CRLF + single space.
        const int maxChars = 74;
        if (line.Length <= maxChars)
        {
            sb.Append(line).Append("\r\n");
            return;
        }

        var offset = 0;
        var first = true;
        while (offset < line.Length)
        {
            var chunkLen = Math.Min(first ? maxChars : maxChars - 1, line.Length - offset);
            if (!first)
            {
                sb.Append(' ');
            }
            sb.Append(line.AsSpan(offset, chunkLen)).Append("\r\n");
            offset += chunkLen;
            first = false;
        }
    }
}

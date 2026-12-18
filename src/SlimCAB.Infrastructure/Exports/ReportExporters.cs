using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Application.Features.Governance;

namespace SlimCAB.Infrastructure.Exports;

/// <summary>
/// Exports RFC 4180 CSV files with UTF-8 BOM for spreadsheet compatibility.
/// </summary>
public sealed class CsvAuditExporter : ICsvAuditExporter
{
    public byte[] ExportChangesCsv(IReadOnlyList<ChangeListItemDto> changes)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Id,Title,SystemCode,SystemName,Team,Category,Status,RiskLevel,ImpactLevel,DowntimeMinutes,PlannedStartUtc,PlannedEndUtc,ActualCompletedAtUtc,CausedIncident,CreatedBy,CreatedAtUtc,ReferenceLinks");

        foreach (var c in changes)
        {
            var links = string.Join("; ", c.ReferenceLinks.Select(l => l.Url));
            sb.AppendLine(string.Join(",",
                Escape(c.Id.ToString()),
                Escape(c.Title),
                Escape(c.SystemCodesDisplay),
                Escape(string.Join(", ", c.AffectedSystems.Select(s => s.Name))),
                Escape(c.SubmittingTeamName),
                Escape(c.Category.ToString()),
                Escape(c.Status.ToString()),
                Escape(c.RiskLevel.ToString()),
                Escape(c.ImpactLevel.ToString()),
                c.DowntimeMinutes.ToString(),
                Escape(c.PlannedStartUtc?.ToString("O") ?? string.Empty),
                Escape(c.PlannedEndUtc?.ToString("O") ?? string.Empty),
                Escape(c.ActualCompletedAtUtc?.ToString("O") ?? string.Empty),
                c.CausedIncident ? "true" : "false",
                Escape(c.CreatedByDisplayName),
                Escape(c.CreatedAtUtc.ToString("O")),
                Escape(links)));
        }

        return WithUtf8Bom(sb.ToString());
    }

    public byte[] ExportSingleChangeAuditCsv(Guid changeId, string title, IReadOnlyList<AuditEventDto> events)
    {
        var sb = new StringBuilder();
        sb.AppendLine("ChangeId,ChangeTitle,EventId,OccurredAtUtc,Actor,Team,EventType,Summary,DetailsJson");

        foreach (var e in events)
        {
            sb.AppendLine(string.Join(",",
                Escape(changeId.ToString()),
                Escape(title),
                Escape(e.Id.ToString()),
                Escape(e.OccurredAtUtc.ToString("O")),
                Escape(e.ActorDisplayName),
                Escape(e.ActorTeamName),
                Escape(e.EventType.ToString()),
                Escape(e.Summary),
                Escape(e.DetailsJson)));
        }

        return WithUtf8Bom(sb.ToString());
    }

    public static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "\"\"";
        }

        var trimmedStart = value.TrimStart(' ');
        var sanitized = trimmedStart.Length > 0 && (trimmedStart[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            ? "'" + value
            : value;

        var escaped = sanitized.Replace("\"", "\"\"", StringComparison.Ordinal);
        return $"\"{escaped}\"";
    }

    private static byte[] WithUtf8Bom(string content)
    {
        var preamble = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(content);
        var result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }
}

/// <summary>
/// Cross-platform TrueType font resolver for MIT-licensed PDFsharp 6.x without GDI+.
/// </summary>
public sealed class CrossPlatformFontResolver : IFontResolver
{
    private static readonly string[] RegularFontCandidates =
    [
        @"C:\Windows\Fonts\arial.ttf",
        @"C:\Windows\Fonts\segoeui.ttf",
        @"C:\Windows\Fonts\calibri.ttf",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
        "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf",
        "/usr/share/fonts/TTF/DejaVuSans.ttf"
    ];

    private static readonly string[] BoldFontCandidates =
    [
        @"C:\Windows\Fonts\arialbd.ttf",
        @"C:\Windows\Fonts\segoeuib.ttf",
        @"C:\Windows\Fonts\calibrib.ttf",
        "/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf",
        "/usr/share/fonts/truetype/liberation/LiberationSans-Bold.ttf",
        "/usr/share/fonts/TTF/DejaVuSans-Bold.ttf"
    ];

    public byte[]? GetFont(string faceName)
    {
        var candidates = faceName.EndsWith("#bold", StringComparison.OrdinalIgnoreCase)
            ? BoldFontCandidates
            : RegularFontCandidates;

        foreach (var path in candidates)
        {
            if (File.Exists(path))
            {
                return File.ReadAllBytes(path);
            }
        }

        foreach (var path in RegularFontCandidates)
        {
            if (File.Exists(path))
            {
                return File.ReadAllBytes(path);
            }
        }

        return null;
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic)
    {
        var key = isBold ? "SlimCabSans#bold" : "SlimCabSans#regular";
        return new FontResolverInfo(key);
    }
}

/// <summary>
/// Generates structured A4 management briefing PDFs using MIT-licensed PDFsharp.
/// </summary>
public sealed class PdfManagementReportExporter : IPdfManagementReportExporter
{
    private static readonly object FontInitLock = new();
    private static bool _fontInitialized;

    public byte[] ExportManagementReportPdf(GovernanceReportDto report, string generatedBy)
    {
        EnsureFontResolver();

        using var document = new PdfDocument();
        document.Info.Title = "SlimCAB Management Change Report";
        document.Info.Author = generatedBy;

        var titleFont = new XFont("SlimCabSans", 18, XFontStyleEx.Bold);
        var headingFont = new XFont("SlimCabSans", 12, XFontStyleEx.Bold);
        var bodyFont = new XFont("SlimCabSans", 9.5, XFontStyleEx.Regular);
        var boldBodyFont = new XFont("SlimCabSans", 9.5, XFontStyleEx.Bold);
        var captionFont = new XFont("SlimCabSans", 8.5, XFontStyleEx.Regular);

        var page = document.AddPage();
        page.Size = PdfSharp.PageSize.A4;
        var gfx = XGraphics.FromPdfPage(page);
        double y = 45;
        const double left = 42;
        const double maxWidth = 510;

        void EnsureSpace(double needed)
        {
            if (y + needed <= 790) return;
            gfx.Dispose();
            page = document.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            gfx = XGraphics.FromPdfPage(page);
            y = 45;
        }

        gfx.DrawString("SlimCAB - IT Change & Governance Report", titleFont, XBrushes.Black, new XPoint(left, y));
        y += 20;
        gfx.DrawString(
            $"Period: {report.FromUtc:yyyy-MM-dd} to {report.ToUtc:yyyy-MM-dd} (UTC)  |  Generated by: {generatedBy}  |  {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC",
            captionFont, XBrushes.DarkSlateGray, new XPoint(left, y));
        y += 14;
        gfx.DrawLine(XPens.Gray, left, y, left + maxWidth, y);
        y += 20;

        gfx.DrawString("Executive KPI Summary", headingFont, XBrushes.Black, new XPoint(left, y));
        y += 18;

        var kpis = new (string Label, string Value)[]
        {
            ("Total Changes", $"{report.TotalChanges} (Standard: {report.StandardCount}, Normal: {report.NormalCount}, Emergency: {report.EmergencyCount})"),
            ("Change Failure Rate", $"{report.ChangeFailureRatePercent:0.0}% ({report.FailedOrIncidentCount} of {report.CompletedOrRolledBackCount} closed)"),
            ("Emergency Change Ratio", $"{report.EmergencyRatioPercent:0.0}%"),
            ("Freeze Exceptions", $"{report.FreezeExceptionsCount}"),
            ("Feedback Completion Rate", $"{report.FeedbackCompletionRatePercent:0.0}%"),
            ("Average Lead Time", $"{report.AverageLeadTimeHours:0.0} hours"),
            ("Closed CAB Meetings", $"{report.ClosedMeetingsCount}")
        };

        foreach (var (label, value) in kpis)
        {
            EnsureSpace(18);
            gfx.DrawString(label + ":", boldBodyFont, XBrushes.Black, new XPoint(left, y));
            gfx.DrawString(value, bodyFont, XBrushes.Black, new XPoint(left + 165, y));
            y += 16;
        }

        void DrawSection(string sectionTitle, IEnumerable<string> lines)
        {
            y += 14;
            EnsureSpace(36);
            gfx.DrawString(sectionTitle, headingFont, XBrushes.Black, new XPoint(left, y));
            y += 16;

            var list = lines.ToList();
            if (list.Count == 0)
            {
                gfx.DrawString("None recorded in this period.", captionFont, XBrushes.DarkSlateGray, new XPoint(left + 8, y));
                y += 14;
                return;
            }

            foreach (var line in list)
            {
                EnsureSpace(16);
                var clipped = line.Length > 98 ? line[..95] + "..." : line;
                gfx.DrawString("- " + clipped, bodyFont, XBrushes.Black, new XPoint(left + 8, y));
                y += 14;
            }
        }

        DrawSection(
            $"Emergency Changes ({report.EmergencyChanges.Count})",
            report.EmergencyChanges.Select(c => $"[{c.SystemCodesDisplay}] {c.Title} ({c.SubmittingTeamName}, {c.Status})"));

        DrawSection(
            $"Failed & Incident Changes ({report.FailedOrIncidentChanges.Count})",
            report.FailedOrIncidentChanges.Select(c => $"[{c.SystemCodesDisplay}] {c.Title} ({c.SubmittingTeamName}, {c.Status})"));

        DrawSection(
            $"Freeze Exceptions ({report.FreezeExceptions.Count})",
            report.FreezeExceptions.Select(f => $"[{f.SystemCode}] {f.Title} ({f.TeamName}) - Reason: {f.ExceptionReason}"));

        gfx.Dispose();
        using var stream = new MemoryStream();
        document.Save(stream, closeStream: false);
        return stream.ToArray();
    }

    private static void EnsureFontResolver()
    {
        if (_fontInitialized) return;
        lock (FontInitLock)
        {
            if (_fontInitialized) return;
            GlobalFontSettings.FontResolver ??= new CrossPlatformFontResolver();
            _fontInitialized = true;
        }
    }
}

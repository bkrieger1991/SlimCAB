using System.Text;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Application.Features.Governance;
using SlimCAB.Domain.Enums;
using SlimCAB.Infrastructure.Exports;

namespace SlimCAB.Tests.Exports;

public class ExportTests
{
    [Fact]
    public void CsvExporter_IncludesUtf8BomAndEscapesSpecialCharacters()
    {
        var exporter = new CsvAuditExporter();
        var item = new ChangeListItemDto(
            Guid.NewGuid(),
            "Fix \"Quotes\", Commas\nAnd Lines",
            "Summary",
            Guid.NewGuid(),
            "ERP Team",
            "ERP",
            "#3B82F6",
            Guid.NewGuid(),
            "ERP-CORE",
            "ERP Core",
            SystemCriticality.High,
            ChangeCategory.Normal,
            ChangeStatus.Approved,
            DateTime.UtcNow,
            DateTime.UtcNow.AddHours(1),
            null,
            ImpactLevel.None,
            0,
            RiskLevel.Medium,
            TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple,
            "",
            false,
            false,
            false,
            "Alice",
            DateTime.UtcNow,
            [new ReferenceLinkDto("https://tracker.internal/1", "Item 1")],
            ["Plant 1"]);

        var bytes = exporter.ExportChangesCsv([item]);

        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        Assert.Contains("\"Fix \"\"Quotes\"\", Commas\nAnd Lines\"", text);
    }

    [Fact]
    public void PdfExporter_ProducesValidPdfDocument()
    {
        var exporter = new PdfManagementReportExporter();
        var now = DateTime.UtcNow;
        var report = new GovernanceReportDto(
            now.AddDays(-30),
            now,
            12, 5, 6, 1,
            10, 1, 10.0, 8.3, 1, 95.0, 24.5, 4,
            [], [], [], []);

        var pdfBytes = exporter.ExportManagementReportPdf(report, "QA Lead");

        Assert.True(pdfBytes.Length > 1000);
        var header = Encoding.ASCII.GetString(pdfBytes, 0, 5);
        Assert.Equal("%PDF-", header);
    }
}

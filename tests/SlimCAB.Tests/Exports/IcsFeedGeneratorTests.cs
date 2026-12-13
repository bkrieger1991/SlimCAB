using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Enums;
using SlimCAB.Infrastructure.Exports;

namespace SlimCAB.Tests.Exports;

public class IcsFeedGeneratorTests
{
    [Fact]
    public void Generate_ProducesValidRfc5545Calendar_WithEscapedSummaryAndUtcDates()
    {
        var generator = new IcsFeedGenerator();
        var start = new DateTime(2026, 12, 20, 6, 0, 0, DateTimeKind.Utc);
        var end = new DateTime(2026, 12, 20, 7, 30, 0, DateTimeKind.Utc);

        var change = new ChangeListItemDto(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            "Upgrade ERP, Step 1; Verify",
            "Line 1\nLine 2",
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
            start,
            end,
            null,
            ImpactLevel.MaintenanceWindow,
            45,
            RiskLevel.Medium,
            TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple,
            "",
            false,
            false,
            false,
            "Alice",
            start.AddDays(-2),
            [],
            []);

        var ics = generator.Generate([change]);

        Assert.Contains("BEGIN:VCALENDAR\r\n", ics);
        Assert.Contains("BEGIN:VEVENT\r\n", ics);
        Assert.Contains("UID:11111111-1111-1111-1111-111111111111@slimcab\r\n", ics);
        Assert.Contains("DTSTART:20261220T060000Z\r\n", ics);
        Assert.Contains("DTEND:20261220T073000Z\r\n", ics);
        Assert.Contains(@"SUMMARY:[ERP-CORE] Upgrade ERP\, Step 1\; Verify", ics);
        Assert.Contains("STATUS:CONFIRMED\r\n", ics);
        Assert.Contains("END:VCALENDAR\r\n", ics);
    }
}

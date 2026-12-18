using SlimCAB.Domain.Services;

namespace SlimCAB.Tests.Domain;

public class ExternalMarkerMatcherTests
{
    private readonly ExternalMarkerMatcher _matcher = new();

    [Fact]
    public void Evaluate_MatchesLabelsTitleAndBodyMarkers_WithOrLogic()
    {
        var labelHit = _matcher.Evaluate(
            itemLabels: ["bug", "CAB-Relevant"],
            rawTitle: "Fix rounding error",
            normalizedBody: "Routine patch",
            labelMarkersCsv: "cab-relevant, change-request",
            titleMarkersCsv: "[CAB]",
            bodyMarkersCsv: "[x] CAB");

        Assert.True(labelHit.IsMatch);
        Assert.Contains(labelHit.MatchedReasons, r => r.Contains("CAB-Relevant", StringComparison.OrdinalIgnoreCase));

        var bodyCheckboxHit = _matcher.Evaluate(
            itemLabels: [],
            rawTitle: "Update TLS cipher suite",
            normalizedBody: "## Checklist\n- [x] CAB-relevant\n- [x] Staging tested",
            labelMarkersCsv: "cab-relevant",
            titleMarkersCsv: "[CAB]",
            bodyMarkersCsv: "[x] CAB-relevant");

        Assert.True(bodyCheckboxHit.IsMatch);
        Assert.Contains(bodyCheckboxHit.MatchedReasons, r => r.Contains("Body", StringComparison.OrdinalIgnoreCase));

        var miss = _matcher.Evaluate(
            itemLabels: ["documentation"],
            rawTitle: "Update README",
            normalizedBody: "- [ ] CAB-relevant",
            labelMarkersCsv: "cab-relevant",
            titleMarkersCsv: "[CAB]",
            bodyMarkersCsv: "[x] CAB-relevant");

        Assert.False(miss.IsMatch);
    }

    [Fact]
    public void Evaluate_ExtractsShortCodeHintsFromBracketedTitleAndColonLabels_AndStripsTitleTag()
    {
        var titleHintResult = _matcher.Evaluate(
            itemLabels: [],
            rawTitle: "[CAB:ERP, MES-CORE] Upgrade PostgreSQL client driver",
            normalizedBody: "Rollout across plant services",
            labelMarkersCsv: "",
            titleMarkersCsv: "[CAB]",
            bodyMarkersCsv: "");

        Assert.True(titleHintResult.IsMatch);
        Assert.Equal(["ERP", "MES-CORE"], titleHintResult.ExtractedCodeHints);
        Assert.Equal("Upgrade PostgreSQL client driver", titleHintResult.CleanedTitle);
        Assert.Equal(
            "erp-service#142: Upgrade PostgreSQL client driver",
            ExternalMarkerMatcher.FormatImportedTitle("erp-service#142", titleHintResult.CleanedTitle));

        var labelHintResult = _matcher.Evaluate(
            itemLabels: ["cab:ERP-API"],
            rawTitle: "Adjust timeout",
            normalizedBody: "",
            labelMarkersCsv: "cab",
            titleMarkersCsv: "",
            bodyMarkersCsv: "");

        Assert.True(labelHintResult.IsMatch);
        Assert.Equal(["ERP-API"], labelHintResult.ExtractedCodeHints);
    }

    [Fact]
    public void ConvertAdfOrPlainText_ExtractsReadableTextFromJiraCloudAdfJson()
    {
        const string adfJson = """
        {
          "type": "doc",
          "version": 1,
          "content": [
            {
              "type": "paragraph",
              "content": [
                { "type": "text", "text": "Database index migration for " },
                { "type": "mention", "attrs": { "id": "123", "text": "@ops-team" } }
              ]
            },
            {
              "type": "bulletList",
              "content": [
                {
                  "type": "listItem",
                  "content": [
                    { "type": "paragraph", "content": [ { "type": "text", "text": "Zero downtime online build" } ] }
                  ]
                },
                {
                  "type": "listItem",
                  "content": [
                    { "type": "paragraph", "content": [ { "type": "text", "text": "[x] CAB-relevant" } ] }
                  ]
                }
              ]
            }
          ]
        }
        """;

        var converted = ExternalMarkerMatcher.ConvertAdfOrPlainText(adfJson);

        Assert.Contains("Database index migration for @ops-team", converted);
        Assert.Contains("- Zero downtime online build", converted);
        Assert.Contains("- [x] CAB-relevant", converted);
        Assert.DoesNotContain("\"type\"", converted);
    }
}

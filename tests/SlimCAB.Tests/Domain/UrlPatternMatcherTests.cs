using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;

namespace SlimCAB.Tests.Domain;

public class UrlPatternMatcherTests
{
    private readonly UrlPatternMatcher _matcher = new();

    [Fact]
    public void Match_UsesPriorityOrder_ForPrefixAndWildcardRules()
    {
        var erpId = Guid.NewGuid();
        var mesId = Guid.NewGuid();

        var rules = new List<UrlMatchRule>
        {
            new()
            {
                Id = Guid.NewGuid(),
                ManagedSystemId = erpId,
                Pattern = "repo.internal/*",
                PatternType = UrlPatternType.Prefix,
                LabelTemplate = "Ref {last}",
                Priority = 100
            },
            new()
            {
                Id = Guid.NewGuid(),
                ManagedSystemId = mesId,
                Pattern = "repo.internal/mes/*",
                PatternType = UrlPatternType.Prefix,
                LabelTemplate = "MES #{last}",
                Priority = 10
            }
        };

        var result = _matcher.Match("https://repo.internal/mes/label-printing/142", rules);

        Assert.NotNull(result);
        Assert.Equal(mesId, result.ManagedSystemId);
        Assert.Equal("MES #142", result.SuggestedLabel);
    }

    [Fact]
    public void Match_ExtractsRegexCaptureGroups_AndIgnoresInvalidRegex()
    {
        var wmsId = Guid.NewGuid();
        var rules = new List<UrlMatchRule>
        {
            new()
            {
                Id = Guid.NewGuid(),
                ManagedSystemId = Guid.NewGuid(),
                Pattern = "[invalid(regex",
                PatternType = UrlPatternType.Regex,
                Priority = 1
            },
            new()
            {
                Id = Guid.NewGuid(),
                ManagedSystemId = wmsId,
                Pattern = @"tracker\.internal/browse/(WMS-\d+)",
                PatternType = UrlPatternType.Regex,
                LabelTemplate = "Item {1}",
                Priority = 5
            }
        };

        var result = _matcher.Match("https://tracker.internal/browse/WMS-4812", rules);

        Assert.NotNull(result);
        Assert.Equal(wmsId, result.ManagedSystemId);
        Assert.Equal("Item WMS-4812", result.SuggestedLabel);
    }

    [Fact]
    public void Match_ReturnsNull_WhenNoRuleMatches()
    {
        var rules = new List<UrlMatchRule>
        {
            new()
            {
                Id = Guid.NewGuid(),
                ManagedSystemId = Guid.NewGuid(),
                Pattern = "repo.internal/erp/*",
                PatternType = UrlPatternType.Prefix,
                Priority = 1
            }
        };

        Assert.Null(_matcher.Match("https://other.internal/docs/page", rules));
    }

    [Fact]
    public void TestRule_EvaluatesPrefixRegexGroupsAndSyntaxErrors()
    {
        var prefixHit = _matcher.TestRule(
            "https://git.internal/erp/order-sync",
            "git.internal/erp/*",
            UrlPatternType.Prefix,
            "ERP #{last}");
        Assert.True(prefixHit.IsMatch);
        Assert.Equal("ERP #order-sync", prefixHit.SuggestedLabel);
        Assert.Null(prefixHit.Error);

        var regexHit = _matcher.TestRule(
            "https://tracker.internal/browse/ERP-778",
            @"tracker\.internal/browse/([A-Z]+)-(\d+)",
            UrlPatternType.Regex,
            "{1} Ticket #{2}");
        Assert.True(regexHit.IsMatch);
        Assert.Equal("ERP Ticket #778", regexHit.SuggestedLabel);
        Assert.Equal(["ERP", "778"], regexHit.CapturedGroups);
        Assert.Null(regexHit.Error);

        var noMatch = _matcher.TestRule(
            "https://other.internal/browse/123",
            @"tracker\.internal/browse/(ERP-\d+)",
            UrlPatternType.Regex,
            "{1}");
        Assert.False(noMatch.IsMatch);
        Assert.Null(noMatch.Error);

        var invalidRegex = _matcher.TestRule(
            "",
            "[invalid(regex",
            UrlPatternType.Regex,
            "{1}");
        Assert.False(invalidRegex.IsMatch);
        Assert.NotNull(invalidRegex.Error);
        Assert.Contains("Invalid regex", invalidRegex.Error);
    }
}

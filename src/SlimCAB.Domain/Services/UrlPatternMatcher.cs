using System.Text.RegularExpressions;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Domain.Services;

public sealed record UrlMatchResult(
    Guid ManagedSystemId,
    string SuggestedLabel,
    Guid MatchedRuleId);

public sealed record UrlRuleTestResult(
    bool IsMatch,
    string? SuggestedLabel,
    string? Error,
    IReadOnlyList<string> CapturedGroups);

/// <summary>
/// Evaluates local URL patterns against pasted reference links without external API calls.
/// </summary>
public sealed class UrlPatternMatcher
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

    public UrlMatchResult? Match(string? rawUrl, IReadOnlyCollection<UrlMatchRule> rules)
    {
        if (string.IsNullOrWhiteSpace(rawUrl) || rules.Count == 0)
        {
            return null;
        }

        var trimmedUrl = rawUrl.Trim();
        var schemelessUrl = StripScheme(trimmedUrl);

        foreach (var rule in rules.Where(r => r.IsActive).OrderBy(r => r.Priority))
        {
            if (string.IsNullOrWhiteSpace(rule.Pattern))
            {
                continue;
            }

            if (rule.PatternType == UrlPatternType.Prefix)
            {
                if (MatchesPrefixOrWildcard(trimmedUrl, schemelessUrl, rule.Pattern.Trim()))
                {
                    var label = FormatLabel(rule.LabelTemplate, trimmedUrl, match: null);
                    return new UrlMatchResult(rule.ManagedSystemId, label, rule.Id);
                }
            }
            else if (rule.PatternType == UrlPatternType.Regex)
            {
                var match = TryRegexMatch(trimmedUrl, rule.Pattern.Trim());
                if (match is { Success: true })
                {
                    var label = FormatLabel(rule.LabelTemplate, trimmedUrl, match);
                    return new UrlMatchResult(rule.ManagedSystemId, label, rule.Id);
                }
            }
        }

        return null;
    }

    public UrlRuleTestResult TestRule(
        string? rawUrl,
        string? pattern,
        UrlPatternType patternType,
        string? labelTemplate)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return new UrlRuleTestResult(false, null, "Enter a pattern to test.", []);
        }

        var trimmedPattern = pattern.Trim();
        var trimmedUrl = rawUrl?.Trim() ?? string.Empty;

        if (patternType == UrlPatternType.Regex)
        {
            Regex regex;
            try
            {
                regex = new Regex(trimmedPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
            }
            catch (ArgumentException ex)
            {
                return new UrlRuleTestResult(false, null, $"Invalid regex: {ex.Message}", []);
            }

            if (trimmedUrl.Length == 0)
            {
                return new UrlRuleTestResult(false, null, null, []);
            }

            Match match;
            try
            {
                match = regex.Match(trimmedUrl);
            }
            catch (RegexMatchTimeoutException)
            {
                return new UrlRuleTestResult(false, null, "Regex evaluation timed out.", []);
            }

            if (!match.Success)
            {
                return new UrlRuleTestResult(false, null, null, []);
            }

            var groups = new List<string>();
            for (var i = 1; i < match.Groups.Count; i++)
            {
                groups.Add(match.Groups[i].Value);
            }

            var label = FormatLabel(labelTemplate ?? string.Empty, trimmedUrl, match);
            return new UrlRuleTestResult(true, label, null, groups);
        }

        if (trimmedUrl.Length == 0)
        {
            return new UrlRuleTestResult(false, null, null, []);
        }

        var schemelessUrl = StripScheme(trimmedUrl);
        if (!MatchesPrefixOrWildcard(trimmedUrl, schemelessUrl, trimmedPattern))
        {
            return new UrlRuleTestResult(false, null, null, []);
        }

        var prefixLabel = FormatLabel(labelTemplate ?? string.Empty, trimmedUrl, match: null);
        return new UrlRuleTestResult(true, prefixLabel, null, []);
    }

    public static string BuildFallbackLabel(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return string.Empty;
        }

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return rawUrl.Trim();
        }

        var segments = uri.AbsolutePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length == 0)
        {
            return uri.Host;
        }

        var tail = segments.Length >= 2
            ? $"{segments[^2]}/{segments[^1]}"
            : segments[^1];

        return $"{uri.Host}/{tail}";
    }

    private static bool MatchesPrefixOrWildcard(string fullUrl, string schemelessUrl, string pattern)
    {
        var candidate = pattern.Contains("://", StringComparison.Ordinal)
            ? fullUrl
            : schemelessUrl;

        if (!pattern.Contains('*', StringComparison.Ordinal))
        {
            return candidate.StartsWith(pattern, StringComparison.OrdinalIgnoreCase);
        }

        var regexPattern = "^" + Regex.Escape(pattern).Replace("\\*", "(.*)") + "$";
        return TryRegexMatch(candidate, regexPattern) is { Success: true };
    }

    private static Match? TryRegexMatch(string input, string pattern)
    {
        try
        {
            var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
            return regex.Match(input);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static string FormatLabel(string template, string rawUrl, Match? match)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return BuildFallbackLabel(rawUrl);
        }

        var result = template;
        if (match is not null)
        {
            for (var i = 1; i < match.Groups.Count; i++)
            {
                result = result.Replace($"{{{i}}}", match.Groups[i].Value, StringComparison.Ordinal);
            }
        }

        if (result.Contains("{last}", StringComparison.Ordinal) && Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
        {
            var last = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
            result = result.Replace("{last}", last, StringComparison.Ordinal);
        }

        return result;
    }

    private static string StripScheme(string url)
    {
        var idx = url.IndexOf("://", StringComparison.Ordinal);
        return idx >= 0 ? url[(idx + 3)..] : url;
    }
}

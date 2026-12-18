using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SlimCAB.Domain.Services;

public sealed record MarkerEvaluationResult(
    bool IsMatch,
    IReadOnlyList<string> MatchedReasons,
    IReadOnlyList<string> ExtractedCodeHints,
    string CleanedTitle);

/// <summary>
/// Evaluates configurable label, title, and body markers against external pull requests or tickets,
/// extracts optional team/system short-code hints (such as [CAB:ERP] or cab:ERP-CORE), and formats text safely.
/// </summary>
public sealed class ExternalMarkerMatcher
{
    public const int MaxTitleLength = 200;
    public const int MaxSummaryLength = 2000;

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

    public static IReadOnlyList<string> ParseMarkerCsv(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return raw
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(x => x.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public MarkerEvaluationResult Evaluate(
        IReadOnlyCollection<string> itemLabels,
        string? rawTitle,
        string? normalizedBody,
        string? labelMarkersCsv,
        string? titleMarkersCsv,
        string? bodyMarkersCsv)
    {
        var labelMarkers = ParseMarkerCsv(labelMarkersCsv);
        var titleMarkers = ParseMarkerCsv(titleMarkersCsv);
        var bodyMarkers = ParseMarkerCsv(bodyMarkersCsv);

        var title = (rawTitle ?? string.Empty).Trim();
        var body = normalizedBody ?? string.Empty;

        var reasons = new List<string>();
        var hints = new List<string>();
        var cleanedTitle = title;

        // 1. Evaluate labels (exact match or <marker>:<CODE> hint)
        if (labelMarkers.Count > 0 && itemLabels.Count > 0)
        {
            foreach (var itemLabel in itemLabels.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()))
            {
                foreach (var marker in labelMarkers)
                {
                    if (string.Equals(itemLabel, marker, StringComparison.OrdinalIgnoreCase))
                    {
                        reasons.Add($"Label '{itemLabel}'");
                    }
                    else if (TryExtractColonHint(itemLabel, marker, out var labelHints))
                    {
                        reasons.Add($"Label '{itemLabel}'");
                        AddUniqueHints(hints, labelHints);
                    }
                }
            }
        }

        // Also inspect labels for "cab:<CODE>" hints when any marker matched or when a bracketed marker like [CAB] is used.
        if (itemLabels.Count > 0)
        {
            foreach (var itemLabel in itemLabels.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim()))
            {
                if (TryExtractColonHint(itemLabel, "cab", out var cabLabelHints))
                {
                    if (labelMarkers.Any(m => string.Equals(StripBrackets(m), "cab", StringComparison.OrdinalIgnoreCase)
                        || m.StartsWith("cab", StringComparison.OrdinalIgnoreCase)))
                    {
                        if (!reasons.Any(r => r.Contains(itemLabel, StringComparison.OrdinalIgnoreCase)))
                        {
                            reasons.Add($"Label '{itemLabel}'");
                        }
                    }

                    AddUniqueHints(hints, cabLabelHints);
                }
            }
        }

        // 2. Evaluate title markers (plain substring or bracketed hint syntax e.g. [CAB] -> [CAB:ERP])
        if (titleMarkers.Count > 0 && title.Length > 0)
        {
            foreach (var marker in titleMarkers)
            {
                var coreTag = StripBrackets(marker);
                if (IsBracketed(marker) && coreTag.Length > 0)
                {
                    var pattern = $@"\[\s*{Regex.Escape(coreTag)}(?:\s*:\s*([^\]]+))?\s*\]";
                    var matches = SafeMatches(title, pattern);
                    if (matches.Count > 0)
                    {
                        foreach (Match m in matches)
                        {
                            reasons.Add($"Title '{m.Value}'");
                            if (m.Groups[1].Success)
                            {
                                AddUniqueHints(hints, SplitHintCodes(m.Groups[1].Value));
                            }
                        }

                        cleanedTitle = SafeReplace(cleanedTitle, pattern, string.Empty);
                        continue;
                    }
                }

                if (title.Contains(marker, StringComparison.OrdinalIgnoreCase))
                {
                    reasons.Add($"Title '{marker}'");
                    cleanedTitle = StripPlainPrefixMarker(cleanedTitle, marker);
                }
            }
        }

        // 3. Evaluate body/description markers (e.g. "[x] CAB" or "[CAB:ERP]" inside PR template)
        if (bodyMarkers.Count > 0 && body.Length > 0)
        {
            foreach (var marker in bodyMarkers)
            {
                var coreTag = StripBrackets(marker);
                if (IsBracketed(marker) && coreTag.Length > 0 && !coreTag.Equals("x", StringComparison.OrdinalIgnoreCase))
                {
                    var pattern = $@"\[\s*{Regex.Escape(coreTag)}(?:\s*:\s*([^\]]+))?\s*\]";
                    var matches = SafeMatches(body, pattern);
                    if (matches.Count > 0)
                    {
                        foreach (Match m in matches)
                        {
                            reasons.Add($"Body '{m.Value}'");
                            if (m.Groups[1].Success)
                            {
                                AddUniqueHints(hints, SplitHintCodes(m.Groups[1].Value));
                            }
                        }

                        continue;
                    }
                }

                if (body.Contains(marker, StringComparison.OrdinalIgnoreCase))
                {
                    reasons.Add($"Body '{marker}'");
                }
            }
        }

        // If already matched via any marker, also check title/body for explicit [CAB:CODE] hint tags to strip & capture.
        if (reasons.Count > 0)
        {
            const string genericCabHintPattern = @"\[\s*CAB\s*:\s*([^\]]+)\s*\]";
            foreach (Match m in SafeMatches(title, genericCabHintPattern))
            {
                if (m.Groups[1].Success)
                {
                    AddUniqueHints(hints, SplitHintCodes(m.Groups[1].Value));
                }
            }

            cleanedTitle = SafeReplace(cleanedTitle, genericCabHintPattern, string.Empty);

            foreach (Match m in SafeMatches(body, genericCabHintPattern))
            {
                if (m.Groups[1].Success)
                {
                    AddUniqueHints(hints, SplitHintCodes(m.Groups[1].Value));
                }
            }
        }

        cleanedTitle = NormalizeCleanedTitle(cleanedTitle, fallbackTitle: title);

        return new MarkerEvaluationResult(
            IsMatch: reasons.Count > 0,
            MatchedReasons: reasons.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            ExtractedCodeHints: hints,
            CleanedTitle: cleanedTitle);
    }

    public static string FormatImportedTitle(string? externalDisplayKey, string? cleanedTitle)
    {
        var title = (cleanedTitle ?? string.Empty).Trim();
        var key = (externalDisplayKey ?? string.Empty).Trim();

        string combined;
        if (string.IsNullOrEmpty(key))
        {
            combined = title;
        }
        else if (string.IsNullOrEmpty(title))
        {
            combined = key;
        }
        else if (title.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase)
            || title.StartsWith(key + " ", StringComparison.OrdinalIgnoreCase)
            || title.StartsWith($"[{key}]", StringComparison.OrdinalIgnoreCase))
        {
            combined = title;
        }
        else
        {
            combined = $"{key}: {title}";
        }

        if (string.IsNullOrWhiteSpace(combined))
        {
            combined = "Imported external change";
        }

        return combined.Length <= MaxTitleLength
            ? combined
            : combined[..(MaxTitleLength - 3)].TrimEnd() + "...";
    }

    public static string NormalizeDescription(string? rawDescription, string fallbackDisplayKey)
    {
        var normalized = ConvertAdfOrPlainText(rawDescription);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return string.IsNullOrWhiteSpace(fallbackDisplayKey)
                ? "Imported from external integration."
                : $"Imported from {fallbackDisplayKey.Trim()}.";
        }

        return normalized.Length <= MaxSummaryLength
            ? normalized
            : normalized[..(MaxSummaryLength - 3)].TrimEnd() + "...";
    }

    /// <summary>
    /// Converts Atlassian Document Format (ADF) JSON or raw Markdown/text into clean normalized text.
    /// </summary>
    public static string ConvertAdfOrPlainText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();
        if (trimmed.StartsWith('{') && trimmed.Contains("\"type\"", StringComparison.Ordinal) && trimmed.Contains("\"doc\"", StringComparison.Ordinal))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("type", out var typeProp)
                    && typeProp.GetString() == "doc")
                {
                    var sb = new StringBuilder();
                    AppendAdfNode(doc.RootElement, sb, listDepth: 0);
                    trimmed = sb.ToString();
                }
            }
            catch (JsonException)
            {
                // Fall back to treating the string as plain text if invalid JSON.
            }
        }

        var unifiedNewlines = trimmed.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var collapsedBlankLines = SafeReplace(unifiedNewlines, @"\n{3,}", "\n\n");
        return collapsedBlankLines.Trim();
    }

    private static void AppendAdfNode(JsonElement node, StringBuilder sb, int listDepth)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var nodeType = node.TryGetProperty("type", out var tp) ? tp.GetString() ?? string.Empty : string.Empty;

        switch (nodeType)
        {
            case "text":
                if (node.TryGetProperty("text", out var txt))
                {
                    sb.Append(txt.GetString());
                }
                return;

            case "hardBreak":
                sb.Append('\n');
                return;

            case "mention":
                if (node.TryGetProperty("attrs", out var mentionAttrs)
                    && mentionAttrs.ValueKind == JsonValueKind.Object
                    && mentionAttrs.TryGetProperty("text", out var mentionText))
                {
                    sb.Append(mentionText.GetString());
                }
                return;

            case "inlineCard":
                if (node.TryGetProperty("attrs", out var cardAttrs)
                    && cardAttrs.ValueKind == JsonValueKind.Object
                    && cardAttrs.TryGetProperty("url", out var cardUrl))
                {
                    sb.Append(cardUrl.GetString());
                }
                return;
        }

        if (nodeType == "listItem")
        {
            if (sb.Length > 0 && sb[^1] != '\n')
            {
                sb.Append('\n');
            }

            sb.Append(new string(' ', Math.Max(0, (listDepth - 1) * 2)));
            sb.Append("- ");
        }

        if (node.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.Array)
        {
            var childDepth = nodeType is "bulletList" or "orderedList" ? listDepth + 1 : listDepth;
            foreach (var child in content.EnumerateArray())
            {
                AppendAdfNode(child, sb, childDepth);
            }
        }

        if (nodeType is "paragraph" or "heading" or "codeBlock" or "blockquote" or "bulletList" or "orderedList")
        {
            if (listDepth == 0)
            {
                if (sb.Length > 0 && sb[^1] != '\n')
                {
                    sb.Append('\n');
                }

                sb.Append('\n');
            }
            else if (sb.Length > 0 && sb[^1] != '\n')
            {
                sb.Append('\n');
            }
        }
    }

    private static bool IsBracketed(string marker)
        => marker.Length >= 3 && marker[0] == '[' && marker[^1] == ']';

    private static string StripBrackets(string marker)
        => IsBracketed(marker) ? marker[1..^1].Trim() : marker.Trim();

    private static bool TryExtractColonHint(string candidate, string markerPrefix, out IReadOnlyList<string> extracted)
    {
        extracted = [];
        var cleanPrefix = StripBrackets(markerPrefix).TrimEnd(':');
        if (cleanPrefix.Length == 0)
        {
            return false;
        }

        if (!candidate.StartsWith(cleanPrefix + ":", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var suffix = candidate[(cleanPrefix.Length + 1)..].Trim();
        var codes = SplitHintCodes(suffix);
        if (codes.Count == 0)
        {
            return false;
        }

        extracted = codes;
        return true;
    }

    private static IReadOnlyList<string> SplitHintCodes(string rawCodes)
        => rawCodes
            .Split([',', ';', '/', '|', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(c => c.Length > 0)
            .ToList();

    private static void AddUniqueHints(List<string> target, IEnumerable<string> candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!target.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            {
                target.Add(candidate);
            }
        }
    }

    private static string StripPlainPrefixMarker(string title, string marker)
    {
        if (title.StartsWith(marker, StringComparison.OrdinalIgnoreCase))
        {
            return title[marker.Length..].TrimStart(' ', ':', '-', '–');
        }

        return title;
    }

    private static string NormalizeCleanedTitle(string candidate, string fallbackTitle)
    {
        var collapsed = SafeReplace(candidate, @"\s{2,}", " ").Trim().TrimStart(':', '-', '–').Trim();
        return collapsed.Length > 0 ? collapsed : fallbackTitle;
    }

    private static MatchCollection SafeMatches(string input, string pattern)
    {
        try
        {
            var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
            return regex.Matches(input);
        }
        catch (RegexMatchTimeoutException)
        {
            return Regex.Matches(string.Empty, "a^");
        }
    }

    private static string SafeReplace(string input, string pattern, string replacement)
    {
        try
        {
            var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
            return regex.Replace(input, replacement);
        }
        catch (RegexMatchTimeoutException)
        {
            return input;
        }
    }
}

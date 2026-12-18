using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Infrastructure.Integrations.Providers;

/// <summary>
/// Read-only issue discovery adapter for Jira Cloud (REST API v3 / ADF) and self-hosted Jira Data Center / Server (REST API v2).
/// </summary>
public sealed class JiraChangeSource : IExternalChangeSource
{
    private static readonly Regex BareProjectKeyListRegex = new(
        @"^[A-Za-z][A-Za-z0-9_]*(\s*[,;]\s*[A-Za-z][A-Za-z0-9_]*)*$",
        RegexOptions.CultureInvariant);

    private static readonly Regex TrailingOrderByRegex = new(
        @"\s+ORDER\s+BY\s+.+$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private readonly ISafeExternalHttpClientFactory _httpFactory;

    public JiraChangeSource(ISafeExternalHttpClientFactory httpFactory)
    {
        _httpFactory = httpFactory;
    }

    public ExternalProviderType ProviderType => ExternalProviderType.Jira;

    public async Task<ExternalFetchOutcome> FetchItemsAsync(
        ExternalConnectionContext context,
        CancellationToken ct = default)
    {
        var baseUrl = context.BaseUrl.Trim().TrimEnd('/');
        var isCloud = IsJiraCloud(baseUrl);
        var jql = BuildJql(context.ScopeFilter, context.LookbackDays);
        var maxResults = Math.Clamp(context.MaxResults, 1, 100);
        const string fields = "summary,description,status,labels,creator,reporter,assignee,updated";
        var queryTail = $"jql={Uri.EscapeDataString(jql)}&maxResults={maxResults}&fields={fields}";

        using var client = _httpFactory.CreateClient();

        var primaryUrl = isCloud
            ? $"{baseUrl}/rest/api/3/search/jql?{queryTail}"
            : $"{baseUrl}/rest/api/2/search?{queryTail}";

        var (failure, doc) = await SendSearchAsync(client, context, primaryUrl, ct);

        // Fallback to classic /rest/api/3/search if an older Cloud/compatible endpoint returns 404 on /search/jql
        if (failure is { HttpStatusCode: 404 } && isCloud)
        {
            var fallbackUrl = $"{baseUrl}/rest/api/3/search?{queryTail}";
            (failure, doc) = await SendSearchAsync(client, context, fallbackUrl, ct);
        }

        if (failure is not null || doc is null)
        {
            return failure ?? ExternalFetchOutcome.Fail("Empty response from Jira.");
        }

        var items = new List<ExternalRawItem>();
        using (doc)
        {
            if (doc.RootElement.TryGetProperty("issues", out var issuesArr) && issuesArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var issueEl in issuesArr.EnumerateArray())
                {
                    var parsed = ParseIssue(baseUrl, issueEl);
                    if (parsed is not null)
                    {
                        items.Add(parsed);
                    }
                }
            }
        }

        return ExternalFetchOutcome.Ok(items);
    }

    internal static bool IsJiraCloud(string baseUrl)
    {
        if (Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri))
        {
            return uri.Host.EndsWith(".atlassian.net", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    public static string BuildJql(string? scopeFilter, int lookbackDays)
    {
        var days = Math.Clamp(lookbackDays, 1, 365);
        var updatedClause = $"updated >= \"-{days}d\"";
        var trimmed = (scopeFilter ?? string.Empty).Trim();

        if (trimmed.Length == 0)
        {
            return $"{updatedClause} ORDER BY updated DESC";
        }

        var withoutOrder = TrailingOrderByRegex.Replace(trimmed, string.Empty).Trim();

        // Check if admin entered simple project keys like "ERP" or "ERP, MES"
        if (!withoutOrder.Contains('=', StringComparison.Ordinal)
            && !withoutOrder.Contains('~', StringComparison.Ordinal)
            && !withoutOrder.Contains(" in ", StringComparison.OrdinalIgnoreCase)
            && !withoutOrder.Contains(" AND ", StringComparison.OrdinalIgnoreCase)
            && !withoutOrder.Contains(" OR ", StringComparison.OrdinalIgnoreCase)
            && BareProjectKeyListRegex.IsMatch(withoutOrder))
        {
            var keys = withoutOrder
                .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(k => $"\"{k.ToUpperInvariant()}\"");
            return $"project in ({string.Join(", ", keys)}) AND {updatedClause} ORDER BY updated DESC";
        }

        return $"({withoutOrder}) AND {updatedClause} ORDER BY updated DESC";
    }

    private static async Task<(ExternalFetchOutcome? Failure, JsonDocument? Document)> SendSearchAsync(
        HttpClient client,
        ExternalConnectionContext context,
        string url,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        ExternalHttpHelper.ApplyAuthentication(req, context);
        return await ExternalHttpHelper.SendAndParseJsonAsync(client, req, "Jira", ct);
    }

    private static ExternalRawItem? ParseIssue(string baseUrl, JsonElement issueEl)
    {
        if (issueEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var id = ExternalHttpHelper.GetString(issueEl, "id") ?? string.Empty;
        var key = ExternalHttpHelper.GetString(issueEl, "key") ?? string.Empty;
        if (string.IsNullOrEmpty(id) && string.IsNullOrEmpty(key))
        {
            return null;
        }

        if (!issueEl.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var summary = ExternalHttpHelper.GetString(fields, "summary") ?? string.Empty;
        var description = string.Empty;
        if (fields.TryGetProperty("description", out var descProp))
        {
            description = descProp.ValueKind switch
            {
                JsonValueKind.String => descProp.GetString() ?? string.Empty,
                JsonValueKind.Object => descProp.GetRawText(), // Jira Cloud v3 ADF JSON
                _ => string.Empty
            };
        }

        var statusName = "Open";
        if (fields.TryGetProperty("status", out var statusObj) && statusObj.ValueKind == JsonValueKind.Object)
        {
            statusName = ExternalHttpHelper.GetString(statusObj, "name") ?? "Open";
        }

        var labels = new List<string>();
        if (fields.TryGetProperty("labels", out var labelsArr) && labelsArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var lbl in labelsArr.EnumerateArray())
            {
                if (lbl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(lbl.GetString()))
                {
                    labels.Add(lbl.GetString()!.Trim());
                }
            }
        }

        var (authorEmail, authorUsername, authorDisplay) = ExtractJiraAuthor(fields);

        var updatedAt = DateTime.UtcNow;
        var updatedRaw = ExternalHttpHelper.GetString(fields, "updated");
        if (!string.IsNullOrWhiteSpace(updatedRaw) && DateTimeOffset.TryParse(updatedRaw, out var dto))
        {
            updatedAt = dto.UtcDateTime;
        }

        var stableId = !string.IsNullOrEmpty(id) ? id : key;
        var displayKey = !string.IsNullOrEmpty(key) ? key : id;

        return new ExternalRawItem(
            ExternalItemId: $"jira:issue:{stableId}",
            DisplayKey: displayKey,
            Title: summary,
            Description: description,
            WebUrl: $"{baseUrl}/browse/{displayKey}",
            ExternalStatus: $"Jira: {statusName}",
            IsDraft: false,
            Labels: labels,
            AuthorEmail: authorEmail,
            AuthorUsername: authorUsername,
            AuthorDisplayName: authorDisplay,
            UpdatedAtUtc: updatedAt);
    }

    private static (string Email, string Username, string DisplayName) ExtractJiraAuthor(JsonElement fields)
    {
        foreach (var candidateField in new[] { "reporter", "creator", "assignee" })
        {
            if (fields.TryGetProperty(candidateField, out var userObj) && userObj.ValueKind == JsonValueKind.Object)
            {
                var email = ExternalHttpHelper.GetString(userObj, "emailAddress") ?? string.Empty;
                var username = ExternalHttpHelper.GetString(userObj, "name")
                    ?? ExternalHttpHelper.GetString(userObj, "accountId")
                    ?? string.Empty;
                var display = ExternalHttpHelper.GetString(userObj, "displayName") ?? username;

                if (!string.IsNullOrEmpty(email) || !string.IsNullOrEmpty(username))
                {
                    return (email, username, display);
                }
            }
        }

        return (string.Empty, string.Empty, string.Empty);
    }
}

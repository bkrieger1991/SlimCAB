using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Infrastructure.Integrations.Providers;

/// <summary>
/// Read-only issue discovery adapter for JetBrains YouTrack Cloud and self-hosted YouTrack Server.
/// </summary>
public sealed class YouTrackChangeSource : IExternalChangeSource
{
    private static readonly Regex BareProjectKeyListRegex = new(
        @"^[A-Za-z][A-Za-z0-9_]*(\s*[,;]\s*[A-Za-z][A-Za-z0-9_]*)*$",
        RegexOptions.CultureInvariant);

    private readonly ISafeExternalHttpClientFactory _httpFactory;

    public YouTrackChangeSource(ISafeExternalHttpClientFactory httpFactory)
    {
        _httpFactory = httpFactory;
    }

    public ExternalProviderType ProviderType => ExternalProviderType.YouTrack;

    public async Task<ExternalFetchOutcome> FetchItemsAsync(
        ExternalConnectionContext context,
        CancellationToken ct = default)
    {
        var (instanceRoot, apiRoot) = ResolveRoots(context.BaseUrl);
        var query = BuildQuery(context.ScopeFilter, context.CutoffUtc);
        var top = Math.Clamp(context.MaxResults, 1, 100);
        const string fields = "id,idReadable,summary,description,updated,tags(name),reporter(login,fullName,email),customFields(name,value(name))";
        var url = $"{apiRoot}/issues?fields={Uri.EscapeDataString(fields)}&$top={top}&query={Uri.EscapeDataString(query)}";

        using var client = _httpFactory.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        ExternalHttpHelper.ApplyAuthentication(req, context);

        var (failure, doc) = await ExternalHttpHelper.SendAndParseJsonAsync(client, req, "YouTrack", ct);
        if (failure is not null || doc is null)
        {
            return failure ?? ExternalFetchOutcome.Fail("Empty response from YouTrack.");
        }

        var items = new List<ExternalRawItem>();
        using (doc)
        {
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var issueEl in doc.RootElement.EnumerateArray())
                {
                    var parsed = ParseIssue(instanceRoot, issueEl);
                    if (parsed is not null)
                    {
                        items.Add(parsed);
                    }
                }
            }
        }

        return ExternalFetchOutcome.Ok(items);
    }

    public static string BuildQuery(string? scopeFilter, DateTime cutoffUtc)
    {
        var updatedClause = $"updated: {cutoffUtc:yyyy-MM-dd} .. *";
        var trimmed = (scopeFilter ?? string.Empty).Trim();

        if (trimmed.Length == 0)
        {
            return $"{updatedClause} sort by: updated desc";
        }

        if (!trimmed.Contains(':', StringComparison.Ordinal)
            && !trimmed.Contains('#', StringComparison.Ordinal)
            && BareProjectKeyListRegex.IsMatch(trimmed))
        {
            var keys = trimmed
                .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(k => $"{{{k}}}");
            return $"project: {string.Join(", ", keys)} {updatedClause} sort by: updated desc";
        }

        return $"({trimmed}) {updatedClause}";
    }

    internal static (string InstanceRoot, string ApiRoot) ResolveRoots(string baseUrl)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith("/api", StringComparison.OrdinalIgnoreCase))
        {
            return (trimmed[..^4], trimmed);
        }

        return (trimmed, $"{trimmed}/api");
    }

    private static ExternalRawItem? ParseIssue(string instanceRoot, JsonElement issueEl)
    {
        if (issueEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var id = ExternalHttpHelper.GetString(issueEl, "id") ?? string.Empty;
        var idReadable = ExternalHttpHelper.GetString(issueEl, "idReadable") ?? string.Empty;
        if (string.IsNullOrEmpty(id) && string.IsNullOrEmpty(idReadable))
        {
            return null;
        }

        var displayKey = !string.IsNullOrEmpty(idReadable) ? idReadable : id;
        var stableId = !string.IsNullOrEmpty(id) ? id : idReadable;

        var labels = new List<string>();
        if (issueEl.TryGetProperty("tags", out var tagsArr) && tagsArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var tag in tagsArr.EnumerateArray())
            {
                var name = ExternalHttpHelper.GetString(tag, "name");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    labels.Add(name.Trim());
                }
            }
        }

        var stateName = "Open";
        if (issueEl.TryGetProperty("customFields", out var cfArr) && cfArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var cf in cfArr.EnumerateArray())
            {
                var cfName = ExternalHttpHelper.GetString(cf, "name") ?? string.Empty;
                if (string.Equals(cfName, "State", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(cfName, "Stage", StringComparison.OrdinalIgnoreCase))
                {
                    if (cf.TryGetProperty("value", out var valObj) && valObj.ValueKind == JsonValueKind.Object)
                    {
                        var extracted = ExternalHttpHelper.GetString(valObj, "name");
                        if (!string.IsNullOrWhiteSpace(extracted))
                        {
                            stateName = extracted;
                            break;
                        }
                    }
                }
            }
        }

        var authorEmail = string.Empty;
        var authorLogin = string.Empty;
        var authorFullName = string.Empty;
        if (issueEl.TryGetProperty("reporter", out var repObj) && repObj.ValueKind == JsonValueKind.Object)
        {
            authorEmail = ExternalHttpHelper.GetString(repObj, "email") ?? string.Empty;
            authorLogin = ExternalHttpHelper.GetString(repObj, "login") ?? string.Empty;
            authorFullName = ExternalHttpHelper.GetString(repObj, "fullName") ?? authorLogin;
        }

        var updatedAt = DateTime.UtcNow;
        if (issueEl.TryGetProperty("updated", out var updProp) && updProp.TryGetInt64(out var epochMs))
        {
            updatedAt = DateTimeOffset.FromUnixTimeMilliseconds(epochMs).UtcDateTime;
        }

        return new ExternalRawItem(
            ExternalItemId: $"yt:issue:{stableId}",
            DisplayKey: displayKey,
            Title: ExternalHttpHelper.GetString(issueEl, "summary") ?? string.Empty,
            Description: ExternalHttpHelper.GetString(issueEl, "description") ?? string.Empty,
            WebUrl: $"{instanceRoot}/issue/{Uri.EscapeDataString(displayKey)}",
            ExternalStatus: $"YouTrack: {stateName}",
            IsDraft: false,
            Labels: labels,
            AuthorEmail: authorEmail,
            AuthorUsername: authorLogin,
            AuthorDisplayName: authorFullName,
            UpdatedAtUtc: updatedAt);
    }
}

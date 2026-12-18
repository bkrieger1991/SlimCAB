using System.Net.Http.Headers;
using System.Text.Json;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Infrastructure.Integrations.Providers;

/// <summary>
/// Read-only merge request discovery adapter for GitLab.com and self-hosted GitLab CE/EE (REST API v4).
/// </summary>
public sealed class GitLabChangeSource : IExternalChangeSource
{
    private readonly ISafeExternalHttpClientFactory _httpFactory;

    public GitLabChangeSource(ISafeExternalHttpClientFactory httpFactory)
    {
        _httpFactory = httpFactory;
    }

    public ExternalProviderType ProviderType => ExternalProviderType.GitLab;

    public async Task<ExternalFetchOutcome> FetchItemsAsync(
        ExternalConnectionContext context,
        CancellationToken ct = default)
    {
        var (apiRoot, isPublicCloud) = ResolveApiRoot(context.BaseUrl);
        var scopeEntries = ExternalHttpHelper.SplitScopeEntries(context.ScopeFilter);

        if (isPublicCloud && scopeEntries.Count == 0)
        {
            return ExternalFetchOutcome.Fail(
                "Specify a GitLab group or namespace/project in Scope Filter when connecting to GitLab.com.");
        }

        var perPage = Math.Clamp(context.MaxResults, 1, 100);
        var updatedAfterIso = Uri.EscapeDataString(context.CutoffUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"));
        var queryTail = $"state=all&order_by=updated_at&sort=desc&updated_after={updatedAfterIso}&per_page={perPage}";

        using var client = _httpFactory.CreateClient();
        var results = new Dictionary<string, ExternalRawItem>(StringComparer.Ordinal);

        if (scopeEntries.Count == 0)
        {
            var globalUrl = $"{apiRoot}/merge_requests?scope=all&{queryTail}";
            var outcome = await FetchAndCollectAsync(client, context, globalUrl, results, ct);
            if (outcome is not null)
            {
                return outcome;
            }
        }
        else
        {
            foreach (var rawEntry in scopeEntries)
            {
                var outcome = await FetchScopedEntryAsync(client, context, apiRoot, rawEntry, queryTail, results, ct);
                if (outcome is not null)
                {
                    return outcome;
                }

                if (results.Count >= context.MaxResults)
                {
                    break;
                }
            }
        }

        return ExternalFetchOutcome.Ok(results.Values.OrderByDescending(x => x.UpdatedAtUtc).ToList());
    }

    internal static (string ApiRoot, bool IsPublicCloud) ResolveApiRoot(string baseUrl)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        var isPublic = false;
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            isPublic = string.Equals(uri.Host, "gitlab.com", StringComparison.OrdinalIgnoreCase);
        }

        if (trimmed.EndsWith("/api/v4", StringComparison.OrdinalIgnoreCase))
        {
            return (trimmed, isPublic);
        }

        return ($"{trimmed}/api/v4", isPublic);
    }

    private static async Task<ExternalFetchOutcome?> FetchScopedEntryAsync(
        HttpClient client,
        ExternalConnectionContext context,
        string apiRoot,
        string rawEntry,
        string queryTail,
        Dictionary<string, ExternalRawItem> results,
        CancellationToken ct)
    {
        if (rawEntry.StartsWith("group:", StringComparison.OrdinalIgnoreCase))
        {
            var groupPath = Uri.EscapeDataString(rawEntry["group:".Length..].Trim('/'));
            return await FetchAndCollectAsync(client, context, $"{apiRoot}/groups/{groupPath}/merge_requests?{queryTail}", results, ct);
        }

        if (rawEntry.StartsWith("project:", StringComparison.OrdinalIgnoreCase))
        {
            var projPath = Uri.EscapeDataString(rawEntry["project:".Length..].Trim('/'));
            return await FetchAndCollectAsync(client, context, $"{apiRoot}/projects/{projPath}/merge_requests?{queryTail}", results, ct);
        }

        var clean = rawEntry.Trim('/');
        var encoded = Uri.EscapeDataString(clean);

        if (!clean.Contains('/', StringComparison.Ordinal))
        {
            return await FetchAndCollectAsync(client, context, $"{apiRoot}/groups/{encoded}/merge_requests?{queryTail}", results, ct);
        }

        // Slash path may be either a project (group/repo) or a nested subgroup (group/subgroup)
        var projectUrl = $"{apiRoot}/projects/{encoded}/merge_requests?{queryTail}";
        var failure = await FetchAndCollectAsync(client, context, projectUrl, results, ct);
        if (failure is { HttpStatusCode: 404 })
        {
            var subgroupUrl = $"{apiRoot}/groups/{encoded}/merge_requests?{queryTail}";
            return await FetchAndCollectAsync(client, context, subgroupUrl, results, ct);
        }

        return failure;
    }

    private static async Task<ExternalFetchOutcome?> FetchAndCollectAsync(
        HttpClient client,
        ExternalConnectionContext context,
        string url,
        Dictionary<string, ExternalRawItem> results,
        CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        ExternalHttpHelper.ApplyAuthentication(req, context);

        var (failure, doc) = await ExternalHttpHelper.SendAndParseJsonAsync(client, req, "GitLab", ct);
        if (failure is not null || doc is null)
        {
            return failure ?? ExternalFetchOutcome.Fail("Empty response from GitLab.");
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var mrEl in doc.RootElement.EnumerateArray())
                {
                    var item = ParseMergeRequest(mrEl);
                    if (item is not null && !results.ContainsKey(item.ExternalItemId))
                    {
                        results[item.ExternalItemId] = item;
                        if (results.Count >= context.MaxResults)
                        {
                            break;
                        }
                    }
                }
            }
        }

        return null;
    }

    private static ExternalRawItem? ParseMergeRequest(JsonElement mrEl)
    {
        if (mrEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var state = ExternalHttpHelper.GetString(mrEl, "state") ?? "opened";
        // Skip unmerged closed or locked MRs
        if (!string.Equals(state, "opened", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(state, "merged", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var id = mrEl.TryGetProperty("id", out var idProp) && idProp.TryGetInt64(out var globalId)
            ? globalId.ToString()
            : string.Empty;
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        var iid = mrEl.TryGetProperty("iid", out var iidProp) && iidProp.TryGetInt32(out var localIid)
            ? localIid
            : 0;

        var isDraft = ExternalHttpHelper.GetBool(mrEl, "draft")
            || ExternalHttpHelper.GetBool(mrEl, "work_in_progress");

        var webUrl = ExternalHttpHelper.GetString(mrEl, "web_url") ?? string.Empty;
        var displayKey = BuildDisplayKey(mrEl, webUrl, iid, id);

        var labels = new List<string>();
        if (mrEl.TryGetProperty("labels", out var labelsArr) && labelsArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var lbl in labelsArr.EnumerateArray())
            {
                if (lbl.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(lbl.GetString()))
                {
                    labels.Add(lbl.GetString()!.Trim());
                }
                else if (lbl.ValueKind == JsonValueKind.Object)
                {
                    var title = ExternalHttpHelper.GetString(lbl, "title") ?? ExternalHttpHelper.GetString(lbl, "name");
                    if (!string.IsNullOrWhiteSpace(title))
                    {
                        labels.Add(title.Trim());
                    }
                }
            }
        }

        var authorUsername = string.Empty;
        var authorDisplay = string.Empty;
        var authorEmail = string.Empty;
        if (mrEl.TryGetProperty("author", out var authorObj) && authorObj.ValueKind == JsonValueKind.Object)
        {
            authorUsername = ExternalHttpHelper.GetString(authorObj, "username") ?? string.Empty;
            authorDisplay = ExternalHttpHelper.GetString(authorObj, "name") ?? authorUsername;
            authorEmail = ExternalHttpHelper.GetString(authorObj, "public_email")
                ?? ExternalHttpHelper.GetString(authorObj, "email")
                ?? string.Empty;
        }

        var updatedAt = DateTime.UtcNow;
        var updatedRaw = ExternalHttpHelper.GetString(mrEl, "updated_at");
        if (!string.IsNullOrWhiteSpace(updatedRaw) && DateTimeOffset.TryParse(updatedRaw, out var dto))
        {
            updatedAt = dto.UtcDateTime;
        }

        var externalStatus = string.Equals(state, "merged", StringComparison.OrdinalIgnoreCase)
            ? "MR Merged"
            : (isDraft ? "MR Draft" : "MR Open");

        return new ExternalRawItem(
            ExternalItemId: $"gl:mr:{id}",
            DisplayKey: displayKey,
            Title: ExternalHttpHelper.GetString(mrEl, "title") ?? string.Empty,
            Description: ExternalHttpHelper.GetString(mrEl, "description") ?? string.Empty,
            WebUrl: webUrl,
            ExternalStatus: externalStatus,
            IsDraft: isDraft,
            Labels: labels,
            AuthorEmail: authorEmail,
            AuthorUsername: authorUsername,
            AuthorDisplayName: authorDisplay,
            UpdatedAtUtc: updatedAt);
    }

    private static string BuildDisplayKey(JsonElement mrEl, string webUrl, int iid, string fallbackId)
    {
        if (mrEl.TryGetProperty("references", out var refsObj) && refsObj.ValueKind == JsonValueKind.Object)
        {
            var fullRef = ExternalHttpHelper.GetString(refsObj, "full");
            if (!string.IsNullOrWhiteSpace(fullRef))
            {
                var bangIdx = fullRef.LastIndexOf('!');
                var slashIdx = bangIdx > 0 ? fullRef.LastIndexOf('/', bangIdx) : -1;
                return slashIdx >= 0 ? fullRef[(slashIdx + 1)..] : fullRef;
            }
        }

        if (!string.IsNullOrWhiteSpace(webUrl) && Uri.TryCreate(webUrl, UriKind.Absolute, out var uri))
        {
            var markerIdx = uri.AbsolutePath.IndexOf("/-/merge_requests/", StringComparison.OrdinalIgnoreCase);
            if (markerIdx > 0)
            {
                var projPart = uri.AbsolutePath[..markerIdx].Trim('/');
                var repoName = projPart.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                if (!string.IsNullOrEmpty(repoName) && iid > 0)
                {
                    return $"{repoName}!{iid}";
                }
            }
        }

        return iid > 0 ? $"MR !{iid}" : fallbackId;
    }
}

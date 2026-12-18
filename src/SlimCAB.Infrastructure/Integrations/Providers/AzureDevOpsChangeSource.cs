using System.Net.Http.Headers;
using System.Text.Json;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Infrastructure.Integrations.Providers;

/// <summary>
/// Read-only pull request discovery adapter for Azure DevOps Services and Azure DevOps Server / TFS.
/// </summary>
public sealed class AzureDevOpsChangeSource : IExternalChangeSource
{
    private readonly ISafeExternalHttpClientFactory _httpFactory;

    public AzureDevOpsChangeSource(ISafeExternalHttpClientFactory httpFactory)
    {
        _httpFactory = httpFactory;
    }

    public ExternalProviderType ProviderType => ExternalProviderType.AzureDevOps;

    public async Task<ExternalFetchOutcome> FetchItemsAsync(
        ExternalConnectionContext context,
        CancellationToken ct = default)
    {
        var baseUrl = context.BaseUrl.Trim().TrimEnd('/');
        var scopeEntries = ExternalHttpHelper.SplitScopeEntries(context.ScopeFilter);
        var top = Math.Clamp(context.MaxResults, 1, 100);
        var endpoints = BuildPullRequestListUrls(baseUrl, scopeEntries, top);

        using var client = _httpFactory.CreateClient();
        var results = new Dictionary<string, ExternalRawItem>(StringComparer.OrdinalIgnoreCase);

        foreach (var endpoint in endpoints)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            ExternalHttpHelper.ApplyAuthentication(req, context);

            var (failure, doc) = await ExternalHttpHelper.SendAndParseJsonAsync(client, req, "Azure DevOps", ct);
            if (failure is not null || doc is null)
            {
                return failure ?? ExternalFetchOutcome.Fail("Empty response from Azure DevOps.");
            }

            var rawElements = new List<JsonElement>();
            using (doc)
            {
                if (doc.RootElement.TryGetProperty("value", out var valArr) && valArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var el in valArr.EnumerateArray())
                    {
                        rawElements.Add(el.Clone());
                    }
                }
            }

            foreach (var prEl in rawElements)
            {
                var item = await ParsePullRequestAsync(client, context, baseUrl, prEl, ct);
                if (item is not null && !results.ContainsKey(item.ExternalItemId))
                {
                    results[item.ExternalItemId] = item;
                    if (results.Count >= context.MaxResults)
                    {
                        break;
                    }
                }
            }

            if (results.Count >= context.MaxResults)
            {
                break;
            }
        }

        return ExternalFetchOutcome.Ok(results.Values.OrderByDescending(x => x.UpdatedAtUtc).ToList());
    }

    internal static IReadOnlyList<string> BuildPullRequestListUrls(
        string baseUrl,
        IReadOnlyList<string> scopeEntries,
        int top)
    {
        if (scopeEntries.Count == 0)
        {
            return [$"{baseUrl}/_apis/git/pullrequests?searchCriteria.status=all&$top={top}&api-version=6.0"];
        }

        var urls = new List<string>(scopeEntries.Count);
        foreach (var entry in scopeEntries)
        {
            var slashIdx = entry.IndexOf('/', StringComparison.Ordinal);
            if (slashIdx > 0 && slashIdx < entry.Length - 1)
            {
                var project = Uri.EscapeDataString(entry[..slashIdx].Trim());
                var repo = Uri.EscapeDataString(entry[(slashIdx + 1)..].Trim());
                urls.Add($"{baseUrl}/{project}/_apis/git/repositories/{repo}/pullrequests?searchCriteria.status=all&$top={top}&api-version=6.0");
            }
            else
            {
                var project = Uri.EscapeDataString(entry.Trim());
                urls.Add($"{baseUrl}/{project}/_apis/git/pullrequests?searchCriteria.status=all&$top={top}&api-version=6.0");
            }
        }

        return urls;
    }

    private static async Task<ExternalRawItem?> ParsePullRequestAsync(
        HttpClient client,
        ExternalConnectionContext context,
        string baseUrl,
        JsonElement prEl,
        CancellationToken ct)
    {
        var status = ExternalHttpHelper.GetString(prEl, "status") ?? "active";
        if (string.Equals(status, "abandoned", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!prEl.TryGetProperty("pullRequestId", out var idProp) || !idProp.TryGetInt32(out var prId))
        {
            return null;
        }

        var isDraft = ExternalHttpHelper.GetBool(prEl, "isDraft");
        if (isDraft && !context.IncludeDraftPullRequests)
        {
            return null;
        }

        var updatedAt = ResolveTimestamp(prEl);
        if (updatedAt < context.CutoffUtc)
        {
            return null;
        }

        var repoId = string.Empty;
        var repoName = string.Empty;
        var repoWebUrl = string.Empty;
        var projectName = string.Empty;

        if (prEl.TryGetProperty("repository", out var repoObj) && repoObj.ValueKind == JsonValueKind.Object)
        {
            repoId = ExternalHttpHelper.GetString(repoObj, "id") ?? string.Empty;
            repoName = ExternalHttpHelper.GetString(repoObj, "name") ?? string.Empty;
            repoWebUrl = ExternalHttpHelper.GetString(repoObj, "webUrl") ?? string.Empty;

            if (repoObj.TryGetProperty("project", out var projObj) && projObj.ValueKind == JsonValueKind.Object)
            {
                projectName = ExternalHttpHelper.GetString(projObj, "name") ?? string.Empty;
            }
        }

        var webUrl = !string.IsNullOrWhiteSpace(repoWebUrl)
            ? $"{repoWebUrl.TrimEnd('/')}/pullrequest/{prId}"
            : (!string.IsNullOrWhiteSpace(projectName) && !string.IsNullOrWhiteSpace(repoName)
                ? $"{baseUrl}/{Uri.EscapeDataString(projectName)}/_git/{Uri.EscapeDataString(repoName)}/pullrequest/{prId}"
                : string.Empty);

        var labels = new List<string>();
        if (prEl.TryGetProperty("labels", out var labelsArr) && labelsArr.ValueKind == JsonValueKind.Array)
        {
            AppendAdoLabels(labelsArr, labels);
        }
        else if (context.LabelMarkers.Count > 0 && !string.IsNullOrEmpty(repoId))
        {
            await TryFetchPullRequestLabelsAsync(client, context, baseUrl, projectName, repoId, prId, labels, ct);
        }

        var authorDisplay = string.Empty;
        var authorEmail = string.Empty;
        if (prEl.TryGetProperty("createdBy", out var createdBy) && createdBy.ValueKind == JsonValueKind.Object)
        {
            authorDisplay = ExternalHttpHelper.GetString(createdBy, "displayName") ?? string.Empty;
            authorEmail = ExternalHttpHelper.GetString(createdBy, "uniqueName") ?? string.Empty;
        }

        var externalStatus = string.Equals(status, "completed", StringComparison.OrdinalIgnoreCase)
            ? "PR Merged"
            : (isDraft ? "PR Draft" : "PR Open");

        var stableRepoKey = !string.IsNullOrEmpty(repoId) ? repoId : repoName;
        var displayKey = !string.IsNullOrEmpty(repoName) ? $"{repoName}!{prId}" : $"PR !{prId}";

        return new ExternalRawItem(
            ExternalItemId: $"ado:pr:{stableRepoKey}:{prId}",
            DisplayKey: displayKey,
            Title: ExternalHttpHelper.GetString(prEl, "title") ?? string.Empty,
            Description: ExternalHttpHelper.GetString(prEl, "description") ?? string.Empty,
            WebUrl: webUrl,
            ExternalStatus: externalStatus,
            IsDraft: isDraft,
            Labels: labels,
            AuthorEmail: authorEmail.Contains('@', StringComparison.Ordinal) ? authorEmail : string.Empty,
            AuthorUsername: authorEmail,
            AuthorDisplayName: authorDisplay,
            UpdatedAtUtc: updatedAt);
    }

    private static async Task TryFetchPullRequestLabelsAsync(
        HttpClient client,
        ExternalConnectionContext context,
        string baseUrl,
        string projectName,
        string repoId,
        int prId,
        List<string> targetLabels,
        CancellationToken ct)
    {
        var projPrefix = string.IsNullOrWhiteSpace(projectName) ? string.Empty : $"/{Uri.EscapeDataString(projectName)}";
        var url = $"{baseUrl}{projPrefix}/_apis/git/repositories/{Uri.EscapeDataString(repoId)}/pullRequests/{prId}/labels?api-version=6.0";

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        ExternalHttpHelper.ApplyAuthentication(req, context);

        var (failure, doc) = await ExternalHttpHelper.SendAndParseJsonAsync(client, req, "Azure DevOps", ct);
        if (failure is not null || doc is null)
        {
            return;
        }

        using (doc)
        {
            if (doc.RootElement.TryGetProperty("value", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                AppendAdoLabels(arr, targetLabels);
            }
        }
    }

    private static void AppendAdoLabels(JsonElement arr, List<string> target)
    {
        foreach (var lbl in arr.EnumerateArray())
        {
            if (lbl.TryGetProperty("active", out var activeProp) && activeProp.ValueKind == JsonValueKind.False)
            {
                continue;
            }

            var name = ExternalHttpHelper.GetString(lbl, "name");
            if (!string.IsNullOrWhiteSpace(name))
            {
                target.Add(name.Trim());
            }
        }
    }

    private static DateTime ResolveTimestamp(JsonElement prEl)
    {
        var closedRaw = ExternalHttpHelper.GetString(prEl, "closedDate");
        if (!string.IsNullOrWhiteSpace(closedRaw) && DateTimeOffset.TryParse(closedRaw, out var closedDto))
        {
            return closedDto.UtcDateTime;
        }

        var createdRaw = ExternalHttpHelper.GetString(prEl, "creationDate");
        if (!string.IsNullOrWhiteSpace(createdRaw) && DateTimeOffset.TryParse(createdRaw, out var createdDto))
        {
            return createdDto.UtcDateTime;
        }

        return DateTime.UtcNow;
    }
}

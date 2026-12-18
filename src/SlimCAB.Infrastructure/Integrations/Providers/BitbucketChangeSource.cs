using System.Net.Http.Headers;
using System.Text.Json;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Infrastructure.Integrations.Providers;

/// <summary>
/// Read-only pull request discovery adapter supporting both Bitbucket Cloud (API v2) and self-hosted Bitbucket Data Center / Server (API v1).
/// </summary>
public sealed class BitbucketChangeSource : IExternalChangeSource
{
    private readonly ISafeExternalHttpClientFactory _httpFactory;

    public BitbucketChangeSource(ISafeExternalHttpClientFactory httpFactory)
    {
        _httpFactory = httpFactory;
    }

    public ExternalProviderType ProviderType => ExternalProviderType.Bitbucket;

    public async Task<ExternalFetchOutcome> FetchItemsAsync(
        ExternalConnectionContext context,
        CancellationToken ct = default)
    {
        var (apiRoot, isCloud) = ResolveBitbucketApiRoot(context.BaseUrl);
        using var client = _httpFactory.CreateClient();

        return isCloud
            ? await FetchCloudPullRequestsAsync(client, context, apiRoot, ct)
            : await FetchDataCenterPullRequestsAsync(client, context, apiRoot, ct);
    }

    internal static (string ApiRoot, bool IsCloud) ResolveBitbucketApiRoot(string baseUrl)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            if (string.Equals(uri.Host, "bitbucket.org", StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Host, "api.bitbucket.org", StringComparison.OrdinalIgnoreCase))
            {
                return ("https://api.bitbucket.org/2.0", true);
            }
        }

        if (trimmed.EndsWith("/rest/api/1.0", StringComparison.OrdinalIgnoreCase)
            || trimmed.EndsWith("/rest/api/latest", StringComparison.OrdinalIgnoreCase))
        {
            return (trimmed, false);
        }

        return ($"{trimmed}/rest/api/1.0", false);
    }

    private static async Task<ExternalFetchOutcome> FetchCloudPullRequestsAsync(
        HttpClient client,
        ExternalConnectionContext context,
        string api2Root,
        CancellationToken ct)
    {
        var scopeEntries = ExternalHttpHelper.SplitScopeEntries(context.ScopeFilter);
        if (scopeEntries.Count == 0)
        {
            return ExternalFetchOutcome.Fail(
                "Specify at least one workspace or workspace/repository in Scope Filter for Bitbucket Cloud.");
        }

        var repoSlugs = new List<string>();
        foreach (var entry in scopeEntries)
        {
            if (entry.Contains('/', StringComparison.Ordinal))
            {
                repoSlugs.Add(entry.Trim('/'));
            }
            else
            {
                var listUrl = $"{api2Root}/repositories/{Uri.EscapeDataString(entry)}?sort=-updated_on&pagelen=15";
                using var listReq = new HttpRequestMessage(HttpMethod.Get, listUrl);
                listReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                ExternalHttpHelper.ApplyAuthentication(listReq, context);

                var (listFail, listDoc) = await ExternalHttpHelper.SendAndParseJsonAsync(client, listReq, "Bitbucket Cloud", ct);
                if (listFail is not null || listDoc is null)
                {
                    return listFail ?? ExternalFetchOutcome.Fail("Empty response from Bitbucket Cloud.");
                }

                using (listDoc)
                {
                    if (listDoc.RootElement.TryGetProperty("values", out var repoArr) && repoArr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var r in repoArr.EnumerateArray())
                        {
                            var fullName = ExternalHttpHelper.GetString(r, "full_name");
                            if (!string.IsNullOrWhiteSpace(fullName))
                            {
                                repoSlugs.Add(fullName);
                            }
                        }
                    }
                }
            }
        }

        var pagelen = Math.Clamp(context.MaxResults, 1, 50);
        var results = new Dictionary<string, ExternalRawItem>(StringComparer.OrdinalIgnoreCase);

        foreach (var fullSlug in repoSlugs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var prUrl = $"{api2Root}/repositories/{fullSlug}/pullrequests?state=OPEN&state=MERGED&sort=-updated_on&pagelen={pagelen}";
            using var req = new HttpRequestMessage(HttpMethod.Get, prUrl);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            ExternalHttpHelper.ApplyAuthentication(req, context);

            var (failure, doc) = await ExternalHttpHelper.SendAndParseJsonAsync(client, req, "Bitbucket Cloud", ct);
            if (failure is not null || doc is null)
            {
                return failure ?? ExternalFetchOutcome.Fail("Empty response from Bitbucket Cloud.");
            }

            using (doc)
            {
                if (doc.RootElement.TryGetProperty("values", out var valArr) && valArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var prEl in valArr.EnumerateArray())
                    {
                        var item = ParseCloudPullRequest(fullSlug, prEl);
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

            if (results.Count >= context.MaxResults)
            {
                break;
            }
        }

        return ExternalFetchOutcome.Ok(results.Values.OrderByDescending(x => x.UpdatedAtUtc).ToList());
    }

    private static async Task<ExternalFetchOutcome> FetchDataCenterPullRequestsAsync(
        HttpClient client,
        ExternalConnectionContext context,
        string api1Root,
        CancellationToken ct)
    {
        var scopeEntries = ExternalHttpHelper.SplitScopeEntries(context.ScopeFilter);
        var limit = Math.Clamp(context.MaxResults, 1, 100);
        var prUrls = new List<string>();

        if (scopeEntries.Count == 0)
        {
            prUrls.Add($"{api1Root}/dashboard/pull-requests?limit={limit}");
        }
        else
        {
            foreach (var entry in scopeEntries)
            {
                var slashIdx = entry.IndexOf('/', StringComparison.Ordinal);
                if (slashIdx > 0 && slashIdx < entry.Length - 1)
                {
                    var project = Uri.EscapeDataString(entry[..slashIdx].Trim());
                    var repo = Uri.EscapeDataString(entry[(slashIdx + 1)..].Trim());
                    prUrls.Add($"{api1Root}/projects/{project}/repos/{repo}/pull-requests?state=ALL&order=NEWEST&limit={limit}");
                }
                else
                {
                    var project = Uri.EscapeDataString(entry.Trim());
                    var reposUrl = $"{api1Root}/projects/{project}/repos?limit=20";
                    using var reposReq = new HttpRequestMessage(HttpMethod.Get, reposUrl);
                    reposReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    ExternalHttpHelper.ApplyAuthentication(reposReq, context);

                    var (repoFail, repoDoc) = await ExternalHttpHelper.SendAndParseJsonAsync(client, reposReq, "Bitbucket Server", ct);
                    if (repoFail is not null || repoDoc is null)
                    {
                        return repoFail ?? ExternalFetchOutcome.Fail("Empty response from Bitbucket Server.");
                    }

                    using (repoDoc)
                    {
                        if (repoDoc.RootElement.TryGetProperty("values", out var reposArr) && reposArr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var r in reposArr.EnumerateArray())
                            {
                                var slug = ExternalHttpHelper.GetString(r, "slug");
                                if (!string.IsNullOrWhiteSpace(slug))
                                {
                                    prUrls.Add($"{api1Root}/projects/{project}/repos/{Uri.EscapeDataString(slug)}/pull-requests?state=ALL&order=NEWEST&limit={limit}");
                                }
                            }
                        }
                    }
                }
            }
        }

        var results = new Dictionary<string, ExternalRawItem>(StringComparer.OrdinalIgnoreCase);

        foreach (var prUrl in prUrls)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, prUrl);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            ExternalHttpHelper.ApplyAuthentication(req, context);

            var (failure, doc) = await ExternalHttpHelper.SendAndParseJsonAsync(client, req, "Bitbucket Server", ct);
            if (failure is not null || doc is null)
            {
                return failure ?? ExternalFetchOutcome.Fail("Empty response from Bitbucket Server.");
            }

            using (doc)
            {
                if (doc.RootElement.TryGetProperty("values", out var valArr) && valArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var prEl in valArr.EnumerateArray())
                    {
                        var item = ParseDataCenterPullRequest(prEl);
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

            if (results.Count >= context.MaxResults)
            {
                break;
            }
        }

        return ExternalFetchOutcome.Ok(results.Values.OrderByDescending(x => x.UpdatedAtUtc).ToList());
    }

    private static ExternalRawItem? ParseCloudPullRequest(string fullRepoSlug, JsonElement prEl)
    {
        if (!prEl.TryGetProperty("id", out var idProp) || !idProp.TryGetInt32(out var prId))
        {
            return null;
        }

        var state = ExternalHttpHelper.GetString(prEl, "state") ?? "OPEN";
        if (string.Equals(state, "DECLINED", StringComparison.OrdinalIgnoreCase)
            || string.Equals(state, "SUPERSEDED", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var isDraft = ExternalHttpHelper.GetBool(prEl, "draft");
        var description = ExternalHttpHelper.GetString(prEl, "description") ?? string.Empty;
        if (string.IsNullOrEmpty(description)
            && prEl.TryGetProperty("summary", out var summaryObj)
            && summaryObj.ValueKind == JsonValueKind.Object)
        {
            description = ExternalHttpHelper.GetString(summaryObj, "raw") ?? string.Empty;
        }

        var webUrl = string.Empty;
        if (prEl.TryGetProperty("links", out var linksObj)
            && linksObj.ValueKind == JsonValueKind.Object
            && linksObj.TryGetProperty("html", out var htmlObj)
            && htmlObj.ValueKind == JsonValueKind.Object)
        {
            webUrl = ExternalHttpHelper.GetString(htmlObj, "href") ?? string.Empty;
        }

        var authorUsername = string.Empty;
        var authorDisplay = string.Empty;
        if (prEl.TryGetProperty("author", out var authorObj) && authorObj.ValueKind == JsonValueKind.Object)
        {
            authorUsername = ExternalHttpHelper.GetString(authorObj, "nickname")
                ?? ExternalHttpHelper.GetString(authorObj, "username")
                ?? string.Empty;
            authorDisplay = ExternalHttpHelper.GetString(authorObj, "display_name") ?? authorUsername;
        }

        var updatedAt = DateTime.UtcNow;
        var updatedRaw = ExternalHttpHelper.GetString(prEl, "updated_on");
        if (!string.IsNullOrWhiteSpace(updatedRaw) && DateTimeOffset.TryParse(updatedRaw, out var dto))
        {
            updatedAt = dto.UtcDateTime;
        }

        var repoShort = fullRepoSlug.Contains('/', StringComparison.Ordinal)
            ? fullRepoSlug.Split('/')[^1]
            : fullRepoSlug;

        var externalStatus = string.Equals(state, "MERGED", StringComparison.OrdinalIgnoreCase)
            ? "PR Merged"
            : (isDraft ? "PR Draft" : "PR Open");

        return new ExternalRawItem(
            ExternalItemId: $"bb:cloud:{fullRepoSlug.ToLowerInvariant()}:{prId}",
            DisplayKey: $"{repoShort}#{prId}",
            Title: ExternalHttpHelper.GetString(prEl, "title") ?? string.Empty,
            Description: description,
            WebUrl: webUrl,
            ExternalStatus: externalStatus,
            IsDraft: isDraft,
            Labels: [],
            AuthorEmail: string.Empty,
            AuthorUsername: authorUsername,
            AuthorDisplayName: authorDisplay,
            UpdatedAtUtc: updatedAt);
    }

    private static ExternalRawItem? ParseDataCenterPullRequest(JsonElement prEl)
    {
        if (!prEl.TryGetProperty("id", out var idProp) || !idProp.TryGetInt32(out var prId))
        {
            return null;
        }

        var state = ExternalHttpHelper.GetString(prEl, "state") ?? "OPEN";
        if (string.Equals(state, "DECLINED", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var isDraft = ExternalHttpHelper.GetBool(prEl, "draft");
        var repoSlug = "repo";
        var projectKey = "PROJ";

        if (prEl.TryGetProperty("toRef", out var toRef)
            && toRef.ValueKind == JsonValueKind.Object
            && toRef.TryGetProperty("repository", out var repoObj)
            && repoObj.ValueKind == JsonValueKind.Object)
        {
            repoSlug = ExternalHttpHelper.GetString(repoObj, "slug") ?? "repo";
            if (repoObj.TryGetProperty("project", out var projObj) && projObj.ValueKind == JsonValueKind.Object)
            {
                projectKey = ExternalHttpHelper.GetString(projObj, "key") ?? "PROJ";
            }
        }

        var webUrl = string.Empty;
        if (prEl.TryGetProperty("links", out var linksObj)
            && linksObj.ValueKind == JsonValueKind.Object
            && linksObj.TryGetProperty("self", out var selfArr)
            && selfArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var linkEl in selfArr.EnumerateArray())
            {
                var href = ExternalHttpHelper.GetString(linkEl, "href");
                if (!string.IsNullOrWhiteSpace(href))
                {
                    webUrl = href;
                    break;
                }
            }
        }

        var authorEmail = string.Empty;
        var authorUsername = string.Empty;
        var authorDisplay = string.Empty;
        if (prEl.TryGetProperty("author", out var authorWrapper)
            && authorWrapper.ValueKind == JsonValueKind.Object
            && authorWrapper.TryGetProperty("user", out var userObj)
            && userObj.ValueKind == JsonValueKind.Object)
        {
            authorEmail = ExternalHttpHelper.GetString(userObj, "emailAddress") ?? string.Empty;
            authorUsername = ExternalHttpHelper.GetString(userObj, "name")
                ?? ExternalHttpHelper.GetString(userObj, "slug")
                ?? string.Empty;
            authorDisplay = ExternalHttpHelper.GetString(userObj, "displayName") ?? authorUsername;
        }

        var updatedAt = DateTime.UtcNow;
        if (prEl.TryGetProperty("updatedDate", out var updProp) && updProp.TryGetInt64(out var epochMs))
        {
            updatedAt = DateTimeOffset.FromUnixTimeMilliseconds(epochMs).UtcDateTime;
        }

        var externalStatus = string.Equals(state, "MERGED", StringComparison.OrdinalIgnoreCase)
            ? "PR Merged"
            : (isDraft ? "PR Draft" : "PR Open");

        return new ExternalRawItem(
            ExternalItemId: $"bb:dc:{projectKey.ToLowerInvariant()}/{repoSlug.ToLowerInvariant()}:{prId}",
            DisplayKey: $"{repoSlug}#{prId}",
            Title: ExternalHttpHelper.GetString(prEl, "title") ?? string.Empty,
            Description: ExternalHttpHelper.GetString(prEl, "description") ?? string.Empty,
            WebUrl: webUrl,
            ExternalStatus: externalStatus,
            IsDraft: isDraft,
            Labels: [],
            AuthorEmail: authorEmail,
            AuthorUsername: authorUsername,
            AuthorDisplayName: authorDisplay,
            UpdatedAtUtc: updatedAt);
    }
}

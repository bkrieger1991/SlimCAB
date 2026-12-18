using System.Net.Http.Headers;
using System.Text.Json;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Infrastructure.Integrations.Providers;

/// <summary>
/// Read-only pull request discovery adapter for GitHub.com and self-hosted GitHub Enterprise Server.
/// </summary>
public sealed class GitHubChangeSource : IExternalChangeSource
{
    private readonly ISafeExternalHttpClientFactory _httpFactory;

    public GitHubChangeSource(ISafeExternalHttpClientFactory httpFactory)
    {
        _httpFactory = httpFactory;
    }

    public ExternalProviderType ProviderType => ExternalProviderType.GitHub;

    public async Task<ExternalFetchOutcome> FetchItemsAsync(
        ExternalConnectionContext context,
        CancellationToken ct = default)
    {
        var (apiRoot, isPublicCloud) = ResolveApiRoot(context.BaseUrl);
        var scopeEntries = ExternalHttpHelper.SplitScopeEntries(context.ScopeFilter);

        if (isPublicCloud && scopeEntries.Count == 0)
        {
            return ExternalFetchOutcome.Fail(
                "Specify an organization, user, or owner/repository in Scope Filter when connecting to GitHub.com.");
        }

        using var client = _httpFactory.CreateClient();
        var perPage = Math.Clamp(context.MaxResults, 1, 100);
        var queryGroups = BuildSearchQueries(context, scopeEntries);
        var results = new Dictionary<string, ExternalRawItem>(StringComparer.Ordinal);

        foreach (var searchQuery in queryGroups)
        {
            var url = $"{apiRoot}/search/issues?q={Uri.EscapeDataString(searchQuery)}&sort=updated&order=desc&per_page={perPage}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            req.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            ExternalHttpHelper.ApplyAuthentication(req, context);

            var (failure, doc) = await ExternalHttpHelper.SendAndParseJsonAsync(client, req, "GitHub", ct);
            if (failure is not null || doc is null)
            {
                return failure ?? ExternalFetchOutcome.Fail("Empty response from GitHub.");
            }

            using (doc)
            {
                if (doc.RootElement.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var itemEl in itemsEl.EnumerateArray())
                    {
                        var parsed = ParseSearchItem(itemEl);
                        if (parsed is not null && !results.ContainsKey(parsed.ExternalItemId))
                        {
                            results[parsed.ExternalItemId] = parsed;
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

    internal static (string ApiRoot, bool IsPublicCloud) ResolveApiRoot(string baseUrl)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            if (string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Host, "api.github.com", StringComparison.OrdinalIgnoreCase))
            {
                return ("https://api.github.com", true);
            }
        }

        if (trimmed.EndsWith("/api/v3", StringComparison.OrdinalIgnoreCase))
        {
            return (trimmed, false);
        }

        return ($"{trimmed}/api/v3", false);
    }

    private static IReadOnlyList<string> BuildSearchQueries(
        ExternalConnectionContext context,
        IReadOnlyList<string> scopeEntries)
    {
        var baseTerms = new List<string>
        {
            "is:pr",
            $"updated:>={context.CutoffUtc:yyyy-MM-dd}"
        };

        if (!context.IncludeDraftPullRequests)
        {
            baseTerms.Add("-is:draft");
        }

        var prefix = string.Join(' ', baseTerms);
        if (scopeEntries.Count == 0)
        {
            return [prefix];
        }

        var qualifiers = new List<string>(scopeEntries.Count);
        foreach (var raw in scopeEntries)
        {
            if (raw.StartsWith("repo:", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("org:", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("user:", StringComparison.OrdinalIgnoreCase))
            {
                qualifiers.Add(raw);
            }
            else if (raw.Contains('/', StringComparison.Ordinal))
            {
                qualifiers.Add($"repo:{raw}");
            }
            else
            {
                qualifiers.Add($"user:{raw}");
            }
        }

        // GitHub Search allows combining multiple repo:/user:/org: qualifiers in one query (up to reasonable URL length).
        return [$"{prefix} {string.Join(' ', qualifiers)}"];
    }

    private static ExternalRawItem? ParseSearchItem(JsonElement itemEl)
    {
        if (itemEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var state = ExternalHttpHelper.GetString(itemEl, "state") ?? "open";
        var isDraft = ExternalHttpHelper.GetBool(itemEl, "draft");
        var isMerged = false;

        if (itemEl.TryGetProperty("pull_request", out var prObj) && prObj.ValueKind == JsonValueKind.Object)
        {
            var mergedAt = ExternalHttpHelper.GetString(prObj, "merged_at");
            isMerged = !string.IsNullOrWhiteSpace(mergedAt);
        }

        // Ignore PRs closed without merging (declined / abandoned)
        if (string.Equals(state, "closed", StringComparison.OrdinalIgnoreCase) && !isMerged)
        {
            return null;
        }

        var id = itemEl.TryGetProperty("id", out var idProp) && idProp.TryGetInt64(out var numId)
            ? numId.ToString()
            : ExternalHttpHelper.GetString(itemEl, "node_id") ?? string.Empty;

        var number = itemEl.TryGetProperty("number", out var numProp) && numProp.TryGetInt32(out var prNum)
            ? prNum
            : 0;

        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        var htmlUrl = ExternalHttpHelper.GetString(itemEl, "html_url") ?? string.Empty;
        var repoName = ExtractRepoName(ExternalHttpHelper.GetString(itemEl, "repository_url"), htmlUrl);
        var displayKey = !string.IsNullOrEmpty(repoName) && number > 0
            ? $"{repoName}#{number}"
            : (number > 0 ? $"PR #{number}" : id);

        var labels = new List<string>();
        if (itemEl.TryGetProperty("labels", out var labelsArr) && labelsArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var lbl in labelsArr.EnumerateArray())
            {
                var name = ExternalHttpHelper.GetString(lbl, "name");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    labels.Add(name.Trim());
                }
            }
        }

        var authorLogin = string.Empty;
        var authorEmail = string.Empty;
        if (itemEl.TryGetProperty("user", out var userObj) && userObj.ValueKind == JsonValueKind.Object)
        {
            authorLogin = ExternalHttpHelper.GetString(userObj, "login") ?? string.Empty;
            authorEmail = ExternalHttpHelper.GetString(userObj, "email") ?? string.Empty;
        }

        var updatedAt = DateTime.UtcNow;
        var updatedRaw = ExternalHttpHelper.GetString(itemEl, "updated_at");
        if (!string.IsNullOrWhiteSpace(updatedRaw) && DateTimeOffset.TryParse(updatedRaw, out var dto))
        {
            updatedAt = dto.UtcDateTime;
        }

        var externalStatus = isMerged
            ? "PR Merged"
            : (isDraft ? "PR Draft" : "PR Open");

        return new ExternalRawItem(
            ExternalItemId: $"gh:pr:{id}",
            DisplayKey: displayKey,
            Title: ExternalHttpHelper.GetString(itemEl, "title") ?? string.Empty,
            Description: ExternalHttpHelper.GetString(itemEl, "body") ?? string.Empty,
            WebUrl: htmlUrl,
            ExternalStatus: externalStatus,
            IsDraft: isDraft,
            Labels: labels,
            AuthorEmail: authorEmail,
            AuthorUsername: authorLogin,
            AuthorDisplayName: authorLogin,
            UpdatedAtUtc: updatedAt);
    }

    private static string ExtractRepoName(string? repositoryApiUrl, string? htmlUrl)
    {
        if (!string.IsNullOrWhiteSpace(repositoryApiUrl))
        {
            var segs = repositoryApiUrl.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segs.Length > 0)
            {
                return segs[^1];
            }
        }

        if (!string.IsNullOrWhiteSpace(htmlUrl) && Uri.TryCreate(htmlUrl, UriKind.Absolute, out var uri))
        {
            var segs = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segs.Length >= 2)
            {
                return segs[1];
            }
        }

        return string.Empty;
    }
}

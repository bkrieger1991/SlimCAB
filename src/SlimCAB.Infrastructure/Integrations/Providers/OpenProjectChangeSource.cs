using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Infrastructure.Integrations.Providers;

/// <summary>
/// Read-only work package discovery adapter for OpenProject Cloud and self-hosted OpenProject (API v3 HAL+JSON).
/// </summary>
public sealed class OpenProjectChangeSource : IExternalChangeSource
{
    private readonly ISafeExternalHttpClientFactory _httpFactory;

    public OpenProjectChangeSource(ISafeExternalHttpClientFactory httpFactory)
    {
        _httpFactory = httpFactory;
    }

    public ExternalProviderType ProviderType => ExternalProviderType.OpenProject;

    public async Task<ExternalFetchOutcome> FetchItemsAsync(
        ExternalConnectionContext context,
        CancellationToken ct = default)
    {
        var (instanceRoot, api3Root) = ResolveRoots(context.BaseUrl);
        var scopeProjects = ExternalHttpHelper.SplitScopeEntries(context.ScopeFilter);
        var pageSize = Math.Clamp(context.MaxResults, 1, 100);

        var cutoffIso = context.CutoffUtc.ToString("yyyy-MM-ddTHH:mm:ssZ");
        var filtersJson = $"[{{\"updatedAt\":{{\"operator\":\">=\",\"values\":[\"{cutoffIso}\"]}}}}]";
        const string sortByJson = "[[\"updatedAt\",\"desc\"]]";
        var queryParams = $"pageSize={pageSize}&sortBy={Uri.EscapeDataString(sortByJson)}&filters={Uri.EscapeDataString(filtersJson)}";

        var endpoints = scopeProjects.Count == 0
            ? new List<string> { $"{api3Root}/work_packages?{queryParams}" }
            : scopeProjects.Select(slug => $"{api3Root}/projects/{Uri.EscapeDataString(slug)}/work_packages?{queryParams}").ToList();

        using var client = _httpFactory.CreateClient();
        var results = new Dictionary<string, ExternalRawItem>(StringComparer.Ordinal);

        foreach (var endpoint in endpoints)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, endpoint);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/hal+json"));
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            ApplyOpenProjectAuth(req, context);

            var (failure, doc) = await ExternalHttpHelper.SendAndParseJsonAsync(client, req, "OpenProject", ct);
            if (failure is not null || doc is null)
            {
                return failure ?? ExternalFetchOutcome.Fail("Empty response from OpenProject.");
            }

            using (doc)
            {
                if (doc.RootElement.TryGetProperty("_embedded", out var embedded)
                    && embedded.ValueKind == JsonValueKind.Object
                    && embedded.TryGetProperty("elements", out var elementsArr)
                    && elementsArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var wpEl in elementsArr.EnumerateArray())
                    {
                        var item = ParseWorkPackage(instanceRoot, wpEl);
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

    internal static (string InstanceRoot, string Api3Root) ResolveRoots(string baseUrl)
    {
        var trimmed = baseUrl.Trim().TrimEnd('/');
        if (trimmed.EndsWith("/api/v3", StringComparison.OrdinalIgnoreCase))
        {
            return (trimmed[..^7], trimmed);
        }

        return (trimmed, $"{trimmed}/api/v3");
    }

    private static void ApplyOpenProjectAuth(HttpRequestMessage request, ExternalConnectionContext context)
    {
        if (context.AuthMode == ExternalAuthMode.BasicCredentials)
        {
            // OpenProject API v3 standard token auth uses username "apikey" + API token
            var effectiveUser = string.IsNullOrWhiteSpace(context.AuthUsername) ? "apikey" : context.AuthUsername;
            var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{effectiveUser}:{context.PlaintextToken}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", encoded);
        }
        else
        {
            ExternalHttpHelper.ApplyAuthentication(request, context);
        }
    }

    private static ExternalRawItem? ParseWorkPackage(string instanceRoot, JsonElement wpEl)
    {
        if (wpEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!wpEl.TryGetProperty("id", out var idProp) || !idProp.TryGetInt64(out var wpId))
        {
            return null;
        }

        var subject = ExternalHttpHelper.GetString(wpEl, "subject") ?? string.Empty;
        var description = string.Empty;
        if (wpEl.TryGetProperty("description", out var descObj) && descObj.ValueKind == JsonValueKind.Object)
        {
            description = ExternalHttpHelper.GetString(descObj, "raw") ?? string.Empty;
        }

        var statusTitle = "Open";
        var authorDisplay = string.Empty;
        var authorEmail = string.Empty;
        var authorLogin = string.Empty;
        var labels = new List<string>();

        if (wpEl.TryGetProperty("_links", out var linksObj) && linksObj.ValueKind == JsonValueKind.Object)
        {
            if (linksObj.TryGetProperty("status", out var statusLink) && statusLink.ValueKind == JsonValueKind.Object)
            {
                statusTitle = ExternalHttpHelper.GetString(statusLink, "title") ?? "Open";
            }

            if (linksObj.TryGetProperty("type", out var typeLink) && typeLink.ValueKind == JsonValueKind.Object)
            {
                var typeTitle = ExternalHttpHelper.GetString(typeLink, "title");
                if (!string.IsNullOrWhiteSpace(typeTitle))
                {
                    labels.Add(typeTitle.Trim());
                }
            }

            if (linksObj.TryGetProperty("category", out var catLink) && catLink.ValueKind == JsonValueKind.Object)
            {
                var catTitle = ExternalHttpHelper.GetString(catLink, "title");
                if (!string.IsNullOrWhiteSpace(catTitle))
                {
                    labels.Add(catTitle.Trim());
                }
            }

            if (linksObj.TryGetProperty("author", out var authorLink) && authorLink.ValueKind == JsonValueKind.Object)
            {
                authorDisplay = ExternalHttpHelper.GetString(authorLink, "title") ?? string.Empty;
            }
        }

        if (wpEl.TryGetProperty("_embedded", out var embObj) && embObj.ValueKind == JsonValueKind.Object)
        {
            if (embObj.TryGetProperty("author", out var embAuthor) && embAuthor.ValueKind == JsonValueKind.Object)
            {
                authorEmail = ExternalHttpHelper.GetString(embAuthor, "email") ?? string.Empty;
                authorLogin = ExternalHttpHelper.GetString(embAuthor, "login") ?? string.Empty;
                if (string.IsNullOrEmpty(authorDisplay))
                {
                    authorDisplay = ExternalHttpHelper.GetString(embAuthor, "name") ?? authorLogin;
                }
            }
        }

        var updatedAt = DateTime.UtcNow;
        var updatedRaw = ExternalHttpHelper.GetString(wpEl, "updatedAt");
        if (!string.IsNullOrWhiteSpace(updatedRaw) && DateTimeOffset.TryParse(updatedRaw, out var dto))
        {
            updatedAt = dto.UtcDateTime;
        }

        return new ExternalRawItem(
            ExternalItemId: $"op:wp:{wpId}",
            DisplayKey: $"WP-{wpId}",
            Title: subject,
            Description: description,
            WebUrl: $"{instanceRoot}/work_packages/{wpId}",
            ExternalStatus: $"OpenProject: {statusTitle}",
            IsDraft: false,
            Labels: labels,
            AuthorEmail: authorEmail,
            AuthorUsername: authorLogin,
            AuthorDisplayName: authorDisplay,
            UpdatedAtUtc: updatedAt);
    }
}

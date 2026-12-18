using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Web.Endpoints;

public sealed class FeedOptions
{
    public const string SectionName = "Feeds";
    public bool AllowAnonymous { get; set; } = false;
    public string ReadOnlyToken { get; set; } = string.Empty;
}

/// <summary>
/// Maps passive pull-based iCalendar (.ics) and read-only JSON feeds.
/// </summary>
public static class FeedEndpoints
{
    public static IEndpointRouteBuilder MapFeedEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/feeds/calendar.ics", async (
            HttpContext httpContext,
            Guid? teamId,
            Guid? systemId,
            Guid? siteId,
            bool? downtimeOnly,
            string? token,
            IOptions<FeedOptions> feedOptions,
            ChangeQueryService changeQueryService,
            IIcsFeedGenerator icsGenerator,
            CancellationToken ct) =>
        {
            if (!IsAuthorizedFeedRequest(httpContext, feedOptions.Value, token))
            {
                return Results.Unauthorized();
            }

            var items = await LoadFeedItemsAsync(changeQueryService, teamId, systemId, siteId, downtimeOnly ?? false, ct);
            var ics = icsGenerator.Generate(items);
            return Results.Text(ics, "text/calendar; charset=utf-8");
        }).AllowAnonymous();

        app.MapGet("/feeds/changes.json", async (
            HttpContext httpContext,
            Guid? teamId,
            Guid? systemId,
            Guid? siteId,
            bool? downtimeOnly,
            string? token,
            IOptions<FeedOptions> feedOptions,
            ChangeQueryService changeQueryService,
            CancellationToken ct) =>
        {
            if (!IsAuthorizedFeedRequest(httpContext, feedOptions.Value, token))
            {
                return Results.Unauthorized();
            }

            var items = await LoadFeedItemsAsync(changeQueryService, teamId, systemId, siteId, downtimeOnly ?? false, ct);
            return Results.Ok(items);
        }).AllowAnonymous();

        return app;
    }

    private static bool IsAuthorizedFeedRequest(HttpContext context, FeedOptions options, string? token)
    {
        if (context.User.Identity?.IsAuthenticated == true)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(options.ReadOnlyToken))
        {
            var candidate = token;
            if (string.IsNullOrWhiteSpace(candidate)
                && context.Request.Headers.TryGetValue("Authorization", out var authHeader))
            {
                var raw = authHeader.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(raw) && raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                {
                    candidate = raw["Bearer ".Length..].Trim();
                }
            }

            if (string.IsNullOrEmpty(candidate))
            {
                return false;
            }

            var expectedBytes = Encoding.UTF8.GetBytes(options.ReadOnlyToken);
            var candidateBytes = Encoding.UTF8.GetBytes(candidate);
            return CryptographicOperations.FixedTimeEquals(expectedBytes, candidateBytes);
        }

        return options.AllowAnonymous;
    }

    private static async Task<IReadOnlyList<ChangeListItemDto>> LoadFeedItemsAsync(
        ChangeQueryService changeQueryService,
        Guid? teamId,
        Guid? systemId,
        Guid? siteId,
        bool downtimeOnly,
        CancellationToken ct)
    {
        var list = await changeQueryService.GetChangesAsync(new ChangeFilterQuery(
            TeamId: teamId,
            SystemId: systemId,
            SiteId: siteId,
            IncludeCompleted: true), ct);

        return list
            .Where(c => c.Status is not ChangeStatus.Draft and not ChangeStatus.Canceled)
            .Where(c => c.PlannedStartUtc.HasValue && c.PlannedEndUtc.HasValue)
            .Where(c => !downtimeOnly || c.ImpactLevel != ImpactLevel.None)
            .ToList();
    }
}

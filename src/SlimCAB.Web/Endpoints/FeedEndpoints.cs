using Microsoft.Extensions.Options;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Web.Endpoints;

public sealed class FeedOptions
{
    public const string SectionName = "Feeds";
    public bool AllowAnonymous { get; set; } = true;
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
        if (!string.IsNullOrWhiteSpace(options.ReadOnlyToken))
        {
            return string.Equals(token, options.ReadOnlyToken, StringComparison.Ordinal)
                || context.User.Identity?.IsAuthenticated == true;
        }

        return options.AllowAnonymous || context.User.Identity?.IsAuthenticated == true;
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

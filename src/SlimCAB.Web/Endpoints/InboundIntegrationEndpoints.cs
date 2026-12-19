using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using SlimCAB.Application.Features.Integrations;

namespace SlimCAB.Web.Endpoints;

/// <summary>
/// Maps the API-key-authenticated inbound push ingestion endpoint for CI/CD pipelines, GitOps, and external automation tools.
/// </summary>
public static class InboundIntegrationEndpoints
{
    private static readonly JsonSerializerOptions IngestJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static IEndpointRouteBuilder MapInboundIntegrationEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/integrations/ingest", async (
            HttpContext httpContext,
            InboundIntegrationService inboundService,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            var rawKey = ExtractApiKey(httpContext.Request);
            if (string.IsNullOrWhiteSpace(rawKey))
            {
                LogInboundAuthFailure(httpContext, loggerFactory, "<missing>", "Missing API key");
                return Results.Json(
                    new { error = "Missing API key. Supply 'Authorization: Bearer <key>' or 'X-Api-Key: <key>'." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            if (!await inboundService.IsValidApiKeyAsync(rawKey, ct))
            {
                LogInboundAuthFailure(httpContext, loggerFactory, GetSafeKeyPrefix(rawKey), "Invalid, expired, or revoked API key");
                return Results.Json(
                    new { error = "Invalid, expired, or revoked API key." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            const int maxPayloadBytes = 64 * 1024;
            if (httpContext.Request.ContentLength is > maxPayloadBytes)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }

            using var buffer = new MemoryStream();
            var chunk = new byte[4096];
            int bytesRead;
            while ((bytesRead = await httpContext.Request.Body.ReadAsync(chunk, ct)) > 0)
            {
                if (buffer.Length + bytesRead > maxPayloadBytes)
                {
                    return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                }

                await buffer.WriteAsync(chunk.AsMemory(0, bytesRead), ct);
            }

            buffer.Position = 0;

            InboundChangeIngestRequest? payload;
            try
            {
                payload = await JsonSerializer.DeserializeAsync<InboundChangeIngestRequest>(
                    buffer,
                    IngestJsonOptions,
                    ct);
            }
            catch (JsonException)
            {
                return Results.BadRequest(new { error = "Invalid JSON request body." });
            }

            var result = await inboundService.IngestAsync(rawKey, payload, ct);
            if (!result.IsAuthenticated)
            {
                return Results.Json(
                    new { error = result.Error ?? "Unauthorized." },
                    statusCode: StatusCodes.Status401Unauthorized);
            }

            if (!result.IsValid || !result.ChangeId.HasValue)
            {
                return Results.BadRequest(new { error = result.Error ?? "Invalid ingest request." });
            }

            var responseBody = new
            {
                changeId = result.ChangeId.Value,
                created = result.WasCreated,
                status = result.Status?.ToString(),
                team = result.ResolvedTeam,
                systems = result.ResolvedSystems,
                routingSource = result.RoutingSource,
                url = $"/changes/{result.ChangeId.Value}"
            };

            return result.WasCreated
                ? Results.Created($"/changes/{result.ChangeId.Value}", responseBody)
                : Results.Ok(responseBody);
        })
        .AllowAnonymous()
        .DisableAntiforgery()
        .RequireRateLimiting("ingest");

        return app;
    }

    private static void LogInboundAuthFailure(HttpContext httpContext, ILoggerFactory loggerFactory, string safePrefix, string reason)
    {
        var logger = loggerFactory.CreateLogger("SlimCAB.Integrations.Inbound");
        var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? string.Empty;
        var traceId = Activity.Current?.Id ?? httpContext.TraceIdentifier;
        logger.LogWarning(
            "AUDIT InboundApiAuthFailed KeyPrefix={KeyPrefix} ClientIp={ClientIp} TraceId={TraceId} Summary={Summary}",
            safePrefix,
            clientIp,
            traceId,
            reason);
    }

    private static string GetSafeKeyPrefix(string rawKey)
    {
        var trimmed = rawKey.Trim();
        if (!trimmed.StartsWith(InboundIntegrationService.KeyTokenPrefix, StringComparison.Ordinal))
        {
            return "<invalid>";
        }

        return trimmed.Length > 13 ? trimmed[..13] : trimmed;
    }

    internal static string? ExtractApiKey(HttpRequest request)
    {
        if (request.Headers.TryGetValue("X-Api-Key", out var apiKeyHeader))
        {
            var val = apiKeyHeader.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(val))
            {
                return val.Trim();
            }
        }

        if (request.Headers.TryGetValue("Authorization", out var authHeader))
        {
            var raw = authHeader.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(raw) && raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return raw["Bearer ".Length..].Trim();
            }
        }

        return null;
    }
}

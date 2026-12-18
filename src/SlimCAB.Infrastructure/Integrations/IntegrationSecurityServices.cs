using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Infrastructure.Integrations;

/// <summary>
/// Encrypts external API tokens at rest using ASP.NET Core Data Protection keys.
/// </summary>
public sealed class DataProtectionTokenProtector : ITokenProtector
{
    public const string Purpose = "SlimCAB.ExternalIntegrations.Credentials.v1";

    private readonly IDataProtector _protector;

    public DataProtectionTokenProtector(IDataProtectionProvider provider)
    {
        _protector = provider.CreateProtector(Purpose);
    }

    public string Protect(string plaintext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plaintext);
        return _protector.Protect(plaintext);
    }

    public string Unprotect(string ciphertext)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ciphertext);
        return _protector.Unprotect(ciphertext);
    }

    public string BuildMaskedHint(string plaintext)
    {
        if (string.IsNullOrWhiteSpace(plaintext))
        {
            return string.Empty;
        }

        var trimmed = plaintext.Trim();
        return trimmed.Length >= 8
            ? $"••••{trimmed[^4..]}"
            : "••••••••";
    }
}

/// <summary>
/// Validates configured integration base URLs and resolved socket IP addresses against SSRF and transport security rules.
/// </summary>
public sealed class ExternalUrlValidator : IExternalUrlValidator
{
    private static readonly HashSet<string> BlockedMetadataHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "metadata",
        "metadata.google.internal",
        "metadata.goog",
        "instance-data"
    };

    private readonly IntegrationSecurityOptions _options;

    public ExternalUrlValidator(IOptions<IntegrationSecurityOptions>? options = null)
    {
        _options = options?.Value ?? new IntegrationSecurityOptions();
    }

    public (bool IsValid, string? Error) ValidateBaseUrl(string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return (false, "Base URL is required.");
        }

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return (false, "Enter a valid absolute URL (for example, https://api.github.com).");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return (false, "Do not embed credentials inside the URL. Use the dedicated API token field.");
        }

        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
        {
            return (false, "Base URL must not contain query parameters or URL fragments.");
        }

        var isHttps = string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
        var isHttp = string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);

        if (!isHttps && !(_options.AllowInsecureHttp && isHttp))
        {
            return (false, "HTTPS is required for external integrations (TISAX transport security).");
        }

        if (string.IsNullOrWhiteSpace(uri.Host))
        {
            return (false, "Base URL host is missing.");
        }

        if (BlockedMetadataHosts.Contains(uri.Host))
        {
            return (false, "Target host is restricted by SSRF security policy.");
        }

        if (!_options.AllowLoopbackHosts
            && (string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)))
        {
            return (false, "Loopback hosts (localhost) are disabled by security policy.");
        }

        if (IPAddress.TryParse(uri.Host, out var literalIp))
        {
            if (IsForbiddenIpAddress(literalIp, _options.AllowLoopbackHosts, out var ipReason))
            {
                return (false, ipReason);
            }
        }

        return (true, null);
    }

    public static bool IsForbiddenIpAddress(IPAddress ip, bool allowLoopback, out string? reason)
    {
        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (IPAddress.IsLoopback(ip))
        {
            if (!allowLoopback)
            {
                reason = "Loopback IP addresses are blocked by SSRF security policy.";
                return true;
            }

            reason = null;
            return false;
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = ip.GetAddressBytes();
            // 0.0.0.0/8 ("this" network)
            if (bytes[0] == 0)
            {
                reason = "Unspecified IPv4 range (0.0.0.0/8) is blocked.";
                return true;
            }

            // 169.254.0.0/16 (Link-local & Cloud Instance Metadata Service IMDS)
            if (bytes[0] == 169 && bytes[1] == 254)
            {
                reason = "Link-local and cloud metadata addresses (169.254.0.0/16) are blocked.";
                return true;
            }

            // 100.100.100.200 (Cloud metadata endpoint)
            if (bytes[0] == 100 && bytes[1] == 100 && bytes[2] == 100 && bytes[3] == 200)
            {
                reason = "Cloud metadata IP address is blocked.";
                return true;
            }

            // 224.0.0.0/4 multicast & 240.0.0.0/4 reserved/broadcast
            if (bytes[0] >= 224)
            {
                reason = "Multicast and reserved IPv4 addresses are blocked.";
                return true;
            }
        }
        else if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.Equals(IPAddress.IPv6Any) || ip.Equals(IPAddress.IPv6None) || ip.IsIPv6LinkLocal || ip.IsIPv6Multicast || ip.IsIPv6SiteLocal)
            {
                reason = "Link-local, multicast, and unspecified IPv6 addresses are blocked.";
                return true;
            }
        }

        reason = null;
        return false;
    }
}

/// <summary>
/// Creates hardened outbound <see cref="HttpClient"/> instances with redirect disabled, DNS-rebinding SSRF checks, and timeouts.
/// </summary>
public interface ISafeExternalHttpClientFactory
{
    HttpClient CreateClient();
}

public sealed class SafeExternalHttpClientFactory : ISafeExternalHttpClientFactory, IDisposable
{
    private const long MaxResponseBytes = 5 * 1024 * 1024;

    private readonly IntegrationSecurityOptions _options;
    private readonly HttpMessageHandler _sharedHandler;
    private readonly bool _disposeHandler;

    public SafeExternalHttpClientFactory(IOptions<IntegrationSecurityOptions>? options = null)
    {
        _options = options?.Value ?? new IntegrationSecurityOptions();
        _sharedHandler = BuildHardenedSocketsHandler(_options);
        _disposeHandler = true;
    }

    /// <summary>
    /// Testing constructor accepting a deterministic stubbed <see cref="HttpMessageHandler"/>.
    /// </summary>
    public SafeExternalHttpClientFactory(HttpMessageHandler testHandler, IntegrationSecurityOptions? options = null)
    {
        _options = options ?? new IntegrationSecurityOptions();
        _sharedHandler = testHandler;
        _disposeHandler = false;
    }

    public HttpClient CreateClient()
    {
        var timeoutSeconds = Math.Clamp(_options.RequestTimeoutSeconds, 3, 120);
        var client = new HttpClient(_sharedHandler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(timeoutSeconds),
            MaxResponseContentBufferSize = MaxResponseBytes
        };
        client.DefaultRequestHeaders.UserAgent.Clear();
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SlimCAB", "1.0"));
        return client;
    }

    private static SocketsHttpHandler BuildHardenedSocketsHandler(IntegrationSecurityOptions options)
    {
        return new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(Math.Clamp(options.RequestTimeoutSeconds, 3, 30)),
            ConnectCallback = async (ctx, ct) =>
            {
                var host = ctx.DnsEndPoint.Host;
                IPAddress[] addresses;

                if (IPAddress.TryParse(host, out var literal))
                {
                    addresses = [literal];
                }
                else
                {
                    addresses = await Dns.GetHostAddressesAsync(host, ct);
                }

                if (addresses.Length == 0)
                {
                    throw new HttpRequestException($"DNS resolution returned no addresses for '{host}'.");
                }

                foreach (var addr in addresses)
                {
                    if (ExternalUrlValidator.IsForbiddenIpAddress(addr, options.AllowLoopbackHosts, out var reason))
                    {
                        throw new InvalidOperationException(reason ?? "Resolved IP address is blocked by SSRF security policy.");
                    }
                }

                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(addresses, ctx.DnsEndPoint.Port, ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };
    }

    public void Dispose()
    {
        if (_disposeHandler)
        {
            _sharedHandler.Dispose();
        }
    }
}

/// <summary>
/// Shared HTTP request helpers for provider adapters (authentication headers, safe JSON reads, and error classification).
/// </summary>
internal static class ExternalHttpHelper
{
    public static void ApplyAuthentication(HttpRequestMessage request, ExternalConnectionContext context)
    {
        if (context.AuthMode == ExternalAuthMode.BasicCredentials)
        {
            var rawCredentials = $"{context.AuthUsername}:{context.PlaintextToken}";
            var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(rawCredentials));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", encoded);
        }
        else
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.PlaintextToken);
        }
    }

    public static async Task<(ExternalFetchOutcome? Failure, JsonDocument? Document)> SendAndParseJsonAsync(
        HttpClient client,
        HttpRequestMessage request,
        string providerDisplayName,
        CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (ExternalFetchOutcome.Fail($"{providerDisplayName} request timed out."), null);
        }
        catch (InvalidOperationException ex)
        {
            return (ExternalFetchOutcome.Fail(ex.Message), null);
        }
        catch (HttpRequestException ex)
        {
            return (ExternalFetchOutcome.Fail($"Network error contacting {providerDisplayName}: {ex.Message}"), null);
        }

        using (response)
        {
            var statusCode = (int)response.StatusCode;
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return (ExternalFetchOutcome.Fail(
                    $"{providerDisplayName} rejected credentials or token scopes (HTTP {statusCode}). Ensure a valid read-only token is configured.",
                    statusCode,
                    isAuthFailure: true), null);
            }

            if (statusCode is >= 300 and < 400)
            {
                return (ExternalFetchOutcome.Fail(
                    $"{providerDisplayName} returned an HTTP {statusCode} redirect. Use the direct API or instance base URL (redirects are blocked to prevent credential leakage).",
                    statusCode), null);
            }

            if (!response.IsSuccessStatusCode)
            {
                return (ExternalFetchOutcome.Fail(
                    $"{providerDisplayName} API returned HTTP {statusCode} ({response.ReasonPhrase}).",
                    statusCode), null);
            }

            try
            {
                var stream = await response.Content.ReadAsStreamAsync(ct);
                var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                return (null, doc);
            }
            catch (JsonException)
            {
                return (ExternalFetchOutcome.Fail(
                    $"{providerDisplayName} returned a non-JSON response. Check the configured Base URL.",
                    statusCode), null);
            }
        }
    }

    public static IReadOnlyList<string> SplitScopeEntries(string? scopeFilter)
    {
        if (string.IsNullOrWhiteSpace(scopeFilter))
        {
            return [];
        }

        return scopeFilter
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string? GetString(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind == JsonValueKind.Object
            && obj.TryGetProperty(propertyName, out var prop)
            && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }

        return null;
    }

    public static bool GetBool(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(propertyName, out var prop))
        {
            return prop.ValueKind == JsonValueKind.True;
        }

        return false;
    }
}

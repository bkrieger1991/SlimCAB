using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace SlimCAB.Tests.Security;

public sealed class UnauthenticatedExposureIntegrationTests : IClassFixture<SlimCabApiFixture>
{
    private readonly SlimCabApiFixture _fixture;

    public UnauthenticatedExposureIntegrationTests(SlimCabApiFixture fixture)
    {
        _fixture = fixture;
    }

    [Theory]
    [InlineData("/api/reports/csv")]
    [InlineData("/api/reports/pdf")]
    public async Task ProtectedReportEndpoints_DoNotExposeDataWithoutAuth(string path)
    {
        using var client = _fixture.CreateNoRedirectClient();
        var response = await client.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/auth/login", response.Headers.Location?.ToString() ?? string.Empty);
        AssertNoSentinels(body);
    }

    [Fact]
    public async Task ProtectedSingleChangeAuditCsv_DoesNotExposeDataWithoutAuth()
    {
        using var client = _fixture.CreateNoRedirectClient();
        var response = await client.GetAsync($"/api/changes/{_fixture.SentinelChangeId:D}/audit.csv");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/auth/login", response.Headers.Location?.ToString() ?? string.Empty);
        AssertNoSentinels(body);
    }

    [Theory]
    [InlineData("/feeds/calendar.ics")]
    [InlineData("/feeds/changes.json")]
    public async Task FeedEndpoints_RejectUnauthenticatedRequestsByDefault(string path)
    {
        using var client = _fixture.CreateNoRedirectClient();
        var response = await client.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        AssertNoSentinels(body);
    }

    [Fact]
    public async Task FeedEndpoints_WithReadOnlyToken_RejectMissingOrWrongToken_AndAllowValidBearer()
    {
        const string feedSecret = "test-feed-secret-token-2026";
        var fixture = new SlimCabApiFixture(
            initializeWithAdminAndData: true,
            extraConfig: new Dictionary<string, string?>
            {
                ["Feeds:ReadOnlyToken"] = feedSecret
            });

        await fixture.InitializeAsync();
        try
        {
            using var client = fixture.CreateNoRedirectClient();

            var missing = await client.GetAsync("/feeds/changes.json");
            Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
            AssertNoSentinels(await missing.Content.ReadAsStringAsync());

            var wrongQuery = await client.GetAsync("/feeds/changes.json?token=wrong-token");
            Assert.Equal(HttpStatusCode.Unauthorized, wrongQuery.StatusCode);
            AssertNoSentinels(await wrongQuery.Content.ReadAsStringAsync());

            using var wrongBearerReq = new HttpRequestMessage(HttpMethod.Get, "/feeds/changes.json");
            wrongBearerReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "wrong-bearer");
            var wrongBearer = await client.SendAsync(wrongBearerReq);
            Assert.Equal(HttpStatusCode.Unauthorized, wrongBearer.StatusCode);
            AssertNoSentinels(await wrongBearer.Content.ReadAsStringAsync());

            using var validBearerReq = new HttpRequestMessage(HttpMethod.Get, "/feeds/changes.json");
            validBearerReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", feedSecret);
            var validBearer = await client.SendAsync(validBearerReq);
            Assert.Equal(HttpStatusCode.OK, validBearer.StatusCode);
            Assert.Contains(SlimCabApiFixture.SentinelTitle, await validBearer.Content.ReadAsStringAsync());
        }
        finally
        {
            await fixture.DisposeAsync();
        }
    }

    [Fact]
    public async Task InboundIngestEndpoint_RejectsMissingOrInvalidApiKeyBeforeBodyParsing_AndCapsPayloadSize()
    {
        using var client = _fixture.CreateNoRedirectClient();

        // Missing API key -> 401
        using var missingReq = new HttpRequestMessage(HttpMethod.Post, "/api/integrations/ingest")
        {
            Content = new StringContent("{\"title\":\"test\"}", Encoding.UTF8, "application/json")
        };
        var missingResp = await client.SendAsync(missingReq);
        Assert.Equal(HttpStatusCode.Unauthorized, missingResp.StatusCode);

        // Invalid API key with malformed JSON -> 401 (not 400, proving pre-body auth)
        using var invalidReq = new HttpRequestMessage(HttpMethod.Post, "/api/integrations/ingest")
        {
            Content = new StringContent("{malformed-json", Encoding.UTF8, "application/json")
        };
        invalidReq.Headers.Add("X-Api-Key", "scab_invalidkey12345678901234567890");
        var invalidResp = await client.SendAsync(invalidReq);
        Assert.Equal(HttpStatusCode.Unauthorized, invalidResp.StatusCode);

        // Valid API key with > 64 KB payload -> 413 Payload Too Large
        var oversizedJson = $"{{\"title\":\"{new string('A', 70 * 1024)}\"}}";
        using var oversizedReq = new HttpRequestMessage(HttpMethod.Post, "/api/integrations/ingest")
        {
            Content = new StringContent(oversizedJson, Encoding.UTF8, "application/json")
        };
        oversizedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _fixture.ValidInboundApiKey);
        var oversizedResp = await client.SendAsync(oversizedReq);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversizedResp.StatusCode);
    }

    [Fact]
    public async Task HeaderSpoofingAndForgedCookies_CannotBypassAuth()
    {
        using var client = _fixture.CreateNoRedirectClient();

        foreach (var path in new[] { "/api/reports/csv", "/feeds/changes.json" })
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, path);
            req.Headers.Add("X-Forwarded-User", "admin");
            req.Headers.Add("X-Remote-User", "admin");
            req.Headers.Add("X-Auth-Request-Role", "Admin");
            req.Headers.Add("Cookie", ".AspNetCore.Cookies=forged-cookie-value-12345");

            var response = await client.SendAsync(req);
            var body = await response.Content.ReadAsStringAsync();

            if (path.StartsWith("/feeds/", StringComparison.Ordinal))
            {
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
                Assert.Contains("/auth/login", response.Headers.Location?.ToString() ?? string.Empty);
            }

            AssertNoSentinels(body);
        }
    }

    [Theory]
    [InlineData("admin", "Admin1234!#+")]
    [InlineData("cab.moderator", "DemoUser!2026")]
    [InlineData("admin", "")]
    public async Task DefaultAndCommonCredentials_AreRejected(string username, string password)
    {
        using var client = _fixture.CreateNoRedirectClient();
        var (token, cookie) = await _fixture.FetchAntiforgeryTokenAsync(client, "/auth/login");

        using var req = new HttpRequestMessage(HttpMethod.Post, "/auth/local-login")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["username"] = username,
                ["password"] = password,
                ["returnUrl"] = "/"
            })
        };
        if (!string.IsNullOrEmpty(cookie))
        {
            req.Headers.Add("Cookie", cookie);
        }

        var response = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Contains("/auth/login?error=invalid", response.Headers.Location?.ToString() ?? string.Empty);
        AssertNoAuthCookieIssued(response);
    }

    [Fact]
    public async Task SetupEndpoint_IsLockedAfterInitialization_AndWorksOnceOnFreshInstance()
    {
        // 1. Initialized fixture: /auth/setup must be locked.
        using (var initClient = _fixture.CreateNoRedirectClient())
        {
            var getSetup = await initClient.GetAsync("/auth/setup");
            Assert.Equal(HttpStatusCode.Redirect, getSetup.StatusCode);
            Assert.Contains("/auth/login", getSetup.Headers.Location?.ToString() ?? string.Empty);

            var (loginToken, loginCookie) = await _fixture.FetchAntiforgeryTokenAsync(initClient, "/auth/login");
            using var postSetup = new HttpRequestMessage(HttpMethod.Post, "/auth/local-setup")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = loginToken,
                    ["username"] = "rogue.admin",
                    ["displayName"] = "Rogue",
                    ["email"] = "rogue@example.com",
                    ["password"] = "RogueStrong!2026",
                    ["confirmPassword"] = "RogueStrong!2026"
                })
            };
            if (!string.IsNullOrEmpty(loginCookie))
            {
                postSetup.Headers.Add("Cookie", loginCookie);
            }

            var postResp = await initClient.SendAsync(postSetup);
            Assert.Equal(HttpStatusCode.Redirect, postResp.StatusCode);
            Assert.Contains("/auth/setup?error=", postResp.Headers.Location?.ToString() ?? string.Empty);
            AssertNoAuthCookieIssued(postResp);
        }

        // 2. Fresh uninitialized fixture: login redirects to /auth/setup, data endpoints stay closed, setup works once.
        var fresh = new SlimCabApiFixture(initializeWithAdminAndData: false);
        await fresh.InitializeAsync();
        try
        {
            using var freshClient = fresh.CreateNoRedirectClient();

            var loginResp = await freshClient.GetAsync("/auth/login");
            Assert.Equal(HttpStatusCode.Redirect, loginResp.StatusCode);
            Assert.Contains("/auth/setup", loginResp.Headers.Location?.ToString() ?? string.Empty);

            var reportResp = await freshClient.GetAsync("/api/reports/csv");
            Assert.Equal(HttpStatusCode.Redirect, reportResp.StatusCode);
            Assert.Contains("/auth/login", reportResp.Headers.Location?.ToString() ?? string.Empty);

            var feedResp = await freshClient.GetAsync("/feeds/changes.json");
            Assert.Equal(HttpStatusCode.Unauthorized, feedResp.StatusCode);

            var (setupToken, setupCookie) = await fresh.FetchAntiforgeryTokenAsync(freshClient, "/auth/setup");
            using var firstSetup = new HttpRequestMessage(HttpMethod.Post, "/auth/local-setup")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = setupToken,
                    ["username"] = "initial.admin",
                    ["displayName"] = "Initial Admin",
                    ["email"] = "init@slimcab.local",
                    ["password"] = "InitialStrong!2026",
                    ["confirmPassword"] = "InitialStrong!2026"
                })
            };
            if (!string.IsNullOrEmpty(setupCookie))
            {
                firstSetup.Headers.Add("Cookie", setupCookie);
            }

            var firstResp = await freshClient.SendAsync(firstSetup);
            Assert.Equal(HttpStatusCode.Redirect, firstResp.StatusCode);
            Assert.Equal("/", firstResp.Headers.Location?.ToString());
            Assert.True(HasAuthCookieIssued(firstResp));

            // Second setup attempt must be rejected.
            var (token2, cookie2) = await fresh.FetchAntiforgeryTokenAsync(freshClient, "/auth/login");
            using var secondSetup = new HttpRequestMessage(HttpMethod.Post, "/auth/local-setup")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["__RequestVerificationToken"] = token2,
                    ["username"] = "second.admin",
                    ["displayName"] = "Second Admin",
                    ["email"] = "second@slimcab.local",
                    ["password"] = "SecondStrong!2026",
                    ["confirmPassword"] = "SecondStrong!2026"
                })
            };
            if (!string.IsNullOrEmpty(cookie2))
            {
                secondSetup.Headers.Add("Cookie", cookie2);
            }

            var secondResp = await freshClient.SendAsync(secondSetup);
            Assert.Equal(HttpStatusCode.Redirect, secondResp.StatusCode);
            Assert.Contains("/auth/setup?error=", secondResp.Headers.Location?.ToString() ?? string.Empty);
            AssertNoAuthCookieIssued(secondResp);
        }
        finally
        {
            await fresh.DisposeAsync();
        }
    }

    [Fact]
    public async Task CsrfAndOpenRedirectAndLogoutMethod_AreEnforced()
    {
        using var client = _fixture.CreateNoRedirectClient();

        // GET /auth/logout must not be allowed.
        var logoutGet = await client.GetAsync("/auth/logout");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, logoutGet.StatusCode);

        // POST /auth/local-login without antiforgery token -> 400 Bad Request.
        using var noCsrfReq = new HttpRequestMessage(HttpMethod.Post, "/auth/local-login")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["username"] = SlimCabApiFixture.AdminUsername,
                ["password"] = SlimCabApiFixture.AdminPassword,
                ["returnUrl"] = "/"
            })
        };
        var noCsrfResp = await client.SendAsync(noCsrfReq);
        Assert.Equal(HttpStatusCode.BadRequest, noCsrfResp.StatusCode);

        // Valid login with protocol-relative external returnUrl must redirect strictly to "/".
        var (token, cookie) = await _fixture.FetchAntiforgeryTokenAsync(client, "/auth/login");
        using var openRedirectReq = new HttpRequestMessage(HttpMethod.Post, "/auth/local-login")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["username"] = SlimCabApiFixture.AdminUsername,
                ["password"] = SlimCabApiFixture.AdminPassword,
                ["returnUrl"] = "//evil.example.com/phish"
            })
        };
        if (!string.IsNullOrEmpty(cookie))
        {
            openRedirectReq.Headers.Add("Cookie", cookie);
        }

        var openRedirectResp = await client.SendAsync(openRedirectReq);
        Assert.Equal(HttpStatusCode.Redirect, openRedirectResp.StatusCode);
        Assert.Equal("/", openRedirectResp.Headers.Location?.ToString());
        Assert.True(HasAuthCookieIssued(openRedirectResp));
    }

    [Fact]
    public async Task BlazorPagesAndHealth_DoNotLeakConfidentialData_AndEmitSecurityHeaders()
    {
        using var client = _fixture.CreateNoRedirectClient();

        var pagePaths = new[]
        {
            "/",
            "/settings",
            "/catalog",
            "/cab-meeting",
            "/reports",
            "/incident-lookup",
            $"/changes/{_fixture.SentinelChangeId:D}"
        };

        foreach (var path in pagePaths)
        {
            var resp = await client.GetAsync(path);
            var body = await resp.Content.ReadAsStringAsync();
            AssertNoSentinels(body);
        }

        var healthResp = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);
        var healthBody = await healthResp.Content.ReadAsStringAsync();
        AssertNoSentinels(healthBody);

        using var doc = JsonDocument.Parse(healthBody);
        var keys = doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(k => k).ToList();
        Assert.Equal(["status", "utc"], keys);

        Assert.True(healthResp.Headers.Contains("X-Content-Type-Options"));
        Assert.True(healthResp.Headers.Contains("X-Frame-Options"));
        Assert.True(healthResp.Headers.Contains("Referrer-Policy"));
        Assert.True(healthResp.Headers.Contains("Cross-Origin-Opener-Policy"));
        Assert.True(healthResp.Headers.Contains("Content-Security-Policy"));
    }

    [Fact]
    public async Task LoginEndpoint_EnforcesRateLimit()
    {
        var isolated = new SlimCabApiFixture(initializeWithAdminAndData: true);
        await isolated.InitializeAsync();
        try
        {
            using var client = isolated.CreateNoRedirectClient();
            var (token, cookie) = await isolated.FetchAntiforgeryTokenAsync(client, "/auth/login");

            var statusCodes = new List<HttpStatusCode>();
            for (var i = 0; i < 12; i++)
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, "/auth/local-login")
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["__RequestVerificationToken"] = token,
                        ["username"] = "nonexistent.user",
                        ["password"] = "WrongPass!2026",
                        ["returnUrl"] = "/"
                    })
                };
                if (!string.IsNullOrEmpty(cookie))
                {
                    req.Headers.Add("Cookie", cookie);
                }

                var resp = await client.SendAsync(req);
                statusCodes.Add(resp.StatusCode);
            }

            Assert.Contains(HttpStatusCode.TooManyRequests, statusCodes);
        }
        finally
        {
            await isolated.DisposeAsync();
        }
    }

    private static void AssertNoSentinels(string body)
    {
        foreach (var sentinel in SlimCabApiFixture.Sentinels)
        {
            Assert.DoesNotContain(sentinel, body, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static bool HasAuthCookieIssued(HttpResponseMessage response)
        => response.Headers.TryGetValues("Set-Cookie", out var setCookies)
            && setCookies.Any(c => c.StartsWith(".AspNetCore.Cookies=", StringComparison.Ordinal));

    private static void AssertNoAuthCookieIssued(HttpResponseMessage response)
        => Assert.False(HasAuthCookieIssued(response), "No authentication cookie should be issued on rejected requests.");
}

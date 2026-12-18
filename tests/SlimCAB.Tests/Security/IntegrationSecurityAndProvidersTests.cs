using System.Net;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Enums;
using SlimCAB.Infrastructure.Integrations;
using SlimCAB.Infrastructure.Integrations.Providers;

namespace SlimCAB.Tests.Security;

public class IntegrationSecurityAndProvidersTests
{
    [Fact]
    public void DataProtectionTokenProtector_EncryptsAtRest_RoundTrips_AndMasksHint()
    {
        var dpProvider = new EphemeralDataProtectionProvider();
        var protector = new DataProtectionTokenProtector(dpProvider);

        const string secret = "ghp_SuperSecretReadOnlyToken9876";
        var encrypted = protector.Protect(secret);

        Assert.NotEqual(secret, encrypted);
        Assert.DoesNotContain("SuperSecret", encrypted, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(secret, protector.Unprotect(encrypted));
        Assert.Equal("••••9876", protector.BuildMaskedHint(secret));
        Assert.Equal("••••••••", protector.BuildMaskedHint("short"));
    }

    [Theory]
    [InlineData("https://api.github.com", true)]
    [InlineData("https://jira.corp.internal", true)]
    [InlineData("https://10.24.10.15:8443", true)]
    [InlineData("http://jira.corp.internal", false)]
    [InlineData("https://user:secret@jira.corp.internal", false)]
    [InlineData("https://localhost:8443", false)]
    [InlineData("https://127.0.0.1", false)]
    [InlineData("https://[::1]", false)]
    [InlineData("https://169.254.169.254", false)]
    [InlineData("https://100.100.100.200", false)]
    [InlineData("https://metadata.google.internal", false)]
    [InlineData("https://0.0.0.0", false)]
    public void ExternalUrlValidator_EnforcesHttps_AndBlocksSsrfTargets(string url, bool expectedValid)
    {
        var validator = new ExternalUrlValidator(Options.Create(new IntegrationSecurityOptions
        {
            AllowInsecureHttp = false,
            AllowLoopbackHosts = false
        }));

        var (isValid, _) = validator.ValidateBaseUrl(url);
        Assert.Equal(expectedValid, isValid);
    }

    [Fact]
    public async Task GitHubChangeSource_ParsesOpenAndMergedPrs_AndSkipsUnmergedClosedPrs()
    {
        const string payload = """
        {
          "total_count": 3,
          "items": [
            {
              "id": 1001,
              "number": 42,
              "title": "[CAB:ERP] Add index on invoices",
              "body": "Improves end-of-month batch query",
              "html_url": "https://github.corp.internal/org/erp-api/pull/42",
              "repository_url": "https://github.corp.internal/api/v3/repos/org/erp-api",
              "state": "open",
              "draft": false,
              "updated_at": "2026-12-18T09:00:00Z",
              "labels": [ { "name": "cab-relevant" } ],
              "user": { "login": "alice", "email": "alice@corp.internal" },
              "pull_request": { "merged_at": null }
            },
            {
              "id": 1002,
              "number": 43,
              "title": "[CAB] Hotfix VAT table",
              "body": "Merged to main awaiting prod deploy",
              "html_url": "https://github.corp.internal/org/erp-api/pull/43",
              "repository_url": "https://github.corp.internal/api/v3/repos/org/erp-api",
              "state": "closed",
              "draft": false,
              "updated_at": "2026-12-18T10:00:00Z",
              "labels": [],
              "user": { "login": "bob" },
              "pull_request": { "merged_at": "2026-12-18T09:55:00Z" }
            },
            {
              "id": 1003,
              "number": 44,
              "title": "[CAB] Abandoned experiment",
              "body": "Closed without merge",
              "html_url": "https://github.corp.internal/org/erp-api/pull/44",
              "repository_url": "https://github.corp.internal/api/v3/repos/org/erp-api",
              "state": "closed",
              "draft": false,
              "updated_at": "2026-12-18T10:05:00Z",
              "labels": [ { "name": "cab-relevant" } ],
              "user": { "login": "bob" },
              "pull_request": { "merged_at": null }
            }
          ]
        }
        """;

        Uri? capturedUri = null;
        string? capturedAuthScheme = null;

        using var factory = new SafeExternalHttpClientFactory(new StubHttpHandler(req =>
        {
            capturedUri = req.RequestUri;
            capturedAuthScheme = req.Headers.Authorization?.Scheme;
            return JsonOk(payload);
        }));

        var source = new GitHubChangeSource(factory);
        var ctx = BuildContext(
            ExternalProviderType.GitHub,
            "https://github.corp.internal",
            ExternalAuthMode.BearerToken,
            scope: "org/erp-api");

        var outcome = await source.FetchItemsAsync(ctx);

        Assert.True(outcome.Success);
        Assert.NotNull(capturedUri);
        Assert.StartsWith("https://github.corp.internal/api/v3/search/issues", capturedUri!.ToString(), StringComparison.Ordinal);
        Assert.Equal("Bearer", capturedAuthScheme);
        Assert.Equal(2, outcome.Items.Count);
        Assert.Contains(outcome.Items, i => i.DisplayKey == "erp-api#42" && i.ExternalStatus == "PR Open");
        Assert.Contains(outcome.Items, i => i.DisplayKey == "erp-api#43" && i.ExternalStatus == "PR Merged");
    }

    [Fact]
    public async Task AzureDevOpsChangeSource_UsesBasicPatAuth_AndSkipsAbandonedPrs()
    {
        const string payload = """
        {
          "value": [
            {
              "pullRequestId": 77,
              "status": "active",
              "isDraft": false,
              "title": "[CAB] Upgrade Redis cache client",
              "description": "Tested in staging",
              "creationDate": "2026-12-18T08:00:00Z",
              "createdBy": { "displayName": "Alice Dev", "uniqueName": "alice@corp.internal" },
              "labels": [ { "name": "cab-relevant", "active": true } ],
              "repository": {
                "id": "repo-guid-1",
                "name": "mes-gateway",
                "webUrl": "https://dev.azure.com/corp/MES/_git/mes-gateway",
                "project": { "name": "MES" }
              }
            },
            {
              "pullRequestId": 78,
              "status": "abandoned",
              "isDraft": false,
              "title": "[CAB] Dropped spike",
              "creationDate": "2026-12-18T08:30:00Z",
              "repository": { "id": "repo-guid-1", "name": "mes-gateway" }
            }
          ]
        }
        """;

        string? authHeader = null;
        using var factory = new SafeExternalHttpClientFactory(new StubHttpHandler(req =>
        {
            authHeader = req.Headers.Authorization?.ToString();
            return JsonOk(payload);
        }));

        var source = new AzureDevOpsChangeSource(factory);
        var ctx = BuildContext(
            ExternalProviderType.AzureDevOps,
            "https://dev.azure.com/corp",
            ExternalAuthMode.BasicCredentials,
            scope: "MES/mes-gateway");

        var outcome = await source.FetchItemsAsync(ctx);

        Assert.True(outcome.Success);
        Assert.NotNull(authHeader);
        Assert.StartsWith("Basic ", authHeader, StringComparison.Ordinal);
        var item = Assert.Single(outcome.Items);
        Assert.Equal("mes-gateway!77", item.DisplayKey);
        Assert.Equal("https://dev.azure.com/corp/MES/_git/mes-gateway/pullrequest/77", item.WebUrl);
        Assert.Equal("alice@corp.internal", item.AuthorEmail);
        Assert.Contains("cab-relevant", item.Labels);
    }

    [Fact]
    public async Task JiraChangeSource_SupportsCloudV3AdfAndProjectKeyJql_AndBlocksRedirects()
    {
        const string jiraCloudPayload = """
        {
          "issues": [
            {
              "id": "20901",
              "key": "ERP-421",
              "fields": {
                "summary": "Migrate SAP connector certificate",
                "description": {
                  "type": "doc",
                  "version": 1,
                  "content": [
                    { "type": "paragraph", "content": [ { "type": "text", "text": "Annual mTLS cert renewal" } ] }
                  ]
                },
                "status": { "name": "Ready for Release" },
                "labels": [ "cab-relevant" ],
                "reporter": { "emailAddress": "erp.lead@corp.internal", "displayName": "ERP Lead" },
                "updated": "2026-12-18T11:00:00Z"
              }
            }
          ]
        }
        """;

        Uri? capturedUri = null;
        using var factory = new SafeExternalHttpClientFactory(new StubHttpHandler(req =>
        {
            capturedUri = req.RequestUri;
            return JsonOk(jiraCloudPayload);
        }));

        var source = new JiraChangeSource(factory);
        var ctx = BuildContext(
            ExternalProviderType.Jira,
            "https://corp.atlassian.net",
            ExternalAuthMode.BasicCredentials,
            username: "svc@corp.internal",
            scope: "ERP, MES");

        var outcome = await source.FetchItemsAsync(ctx);

        Assert.True(outcome.Success);
        Assert.Contains("/rest/api/3/search/jql", capturedUri!.AbsolutePath, StringComparison.Ordinal);
        var jql = JiraChangeSource.BuildJql("ERP, MES", 14);
        Assert.Contains("project in (\"ERP\", \"MES\")", jql, StringComparison.Ordinal);

        var issue = Assert.Single(outcome.Items);
        Assert.Equal("ERP-421", issue.DisplayKey);
        Assert.Equal("https://corp.atlassian.net/browse/ERP-421", issue.WebUrl);
        Assert.Equal("Jira: Ready for Release", issue.ExternalStatus);
        Assert.Equal("erp.lead@corp.internal", issue.AuthorEmail);

        // Verify HTTP 302 redirects are blocked rather than followed
        using var redirectFactory = new SafeExternalHttpClientFactory(new StubHttpHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.Found)));
        var redirectOutcome = await new JiraChangeSource(redirectFactory).FetchItemsAsync(ctx);
        Assert.False(redirectOutcome.Success);
        Assert.Contains("redirect", redirectOutcome.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BitbucketChangeSource_SupportsDataCenterEpochTimestamps_AndSkipsDeclinedPrs()
    {
        var recentEpochMs = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var dcPayload = $$"""
        {
          "values": [
            {
              "id": 19,
              "title": "[CAB] Firewall rule update for OPC-UA",
              "description": "- [x] CAB-relevant",
              "state": "MERGED",
              "draft": false,
              "updatedDate": {{recentEpochMs}},
              "toRef": {
                "repository": {
                  "slug": "plant-firewall",
                  "project": { "key": "INFRA" }
                }
              },
              "author": {
                "user": {
                  "name": "netadmin",
                  "emailAddress": "netadmin@corp.internal",
                  "displayName": "Net Admin"
                }
              },
              "links": {
                "self": [ { "href": "https://bitbucket.corp.internal/projects/INFRA/repos/plant-firewall/pull-requests/19" } ]
              }
            },
            {
              "id": 20,
              "title": "[CAB] Declined draft",
              "state": "DECLINED",
              "updatedDate": {{recentEpochMs}}
            }
          ]
        }
        """;

        using var factory = new SafeExternalHttpClientFactory(new StubHttpHandler(_ => JsonOk(dcPayload)));
        var source = new BitbucketChangeSource(factory);
        var ctx = BuildContext(
            ExternalProviderType.Bitbucket,
            "https://bitbucket.corp.internal",
            ExternalAuthMode.BearerToken,
            scope: "INFRA/plant-firewall");

        var outcome = await source.FetchItemsAsync(ctx);

        Assert.True(outcome.Success);
        var pr = Assert.Single(outcome.Items);
        Assert.Equal("plant-firewall#19", pr.DisplayKey);
        Assert.Equal("PR Merged", pr.ExternalStatus);
        Assert.Equal("netadmin@corp.internal", pr.AuthorEmail);
    }

    [Fact]
    public async Task GitLabChangeSource_FallsBackFromProjectToSubgroupOn404_AndSkipsClosedUnmergedMrs()
    {
        const string gitlabPayload = """
        [
          {
            "id": 9001,
            "iid": 54,
            "title": "[CAB:ERP] Add SEPA XML validation",
            "description": "Validated against schema v3",
            "state": "opened",
            "draft": false,
            "updated_at": "2026-12-18T11:30:00Z",
            "web_url": "https://gitlab.corp.internal/org/erp/erp-payments/-/merge_requests/54",
            "references": { "full": "org/erp/erp-payments!54" },
            "labels": [ "cab-relevant", "sepa" ],
            "author": { "username": "alice", "name": "Alice Dev", "public_email": "alice@corp.internal" }
          },
          {
            "id": 9002,
            "iid": 55,
            "title": "[CAB] Closed without merge",
            "state": "closed",
            "updated_at": "2026-12-18T11:40:00Z",
            "web_url": "https://gitlab.corp.internal/org/erp/erp-payments/-/merge_requests/55"
          }
        ]
        """;

        var requestedPaths = new List<string>();
        using var factory = new SafeExternalHttpClientFactory(new StubHttpHandler(req =>
        {
            var path = req.RequestUri!.AbsolutePath;
            requestedPaths.Add(path);
            if (path.Contains("/projects/", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            return JsonOk(gitlabPayload);
        }));

        var source = new GitLabChangeSource(factory);
        var ctx = BuildContext(
            ExternalProviderType.GitLab,
            "https://gitlab.corp.internal",
            ExternalAuthMode.BearerToken,
            scope: "org/erp");

        var outcome = await source.FetchItemsAsync(ctx);

        Assert.True(outcome.Success);
        Assert.Equal(2, requestedPaths.Count);
        Assert.Contains(requestedPaths, p => p.Contains("/api/v4/projects/org%2Ferp/merge_requests", StringComparison.Ordinal));
        Assert.Contains(requestedPaths, p => p.Contains("/api/v4/groups/org%2Ferp/merge_requests", StringComparison.Ordinal));

        var mr = Assert.Single(outcome.Items);
        Assert.Equal("erp-payments!54", mr.DisplayKey);
        Assert.Equal("MR Open", mr.ExternalStatus);
        Assert.Equal("alice@corp.internal", mr.AuthorEmail);
        Assert.Contains("cab-relevant", mr.Labels);
    }

    [Fact]
    public async Task YouTrackChangeSource_ParsesTagsStateAndEpochTimestamps()
    {
        var epochMs = new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var payload = $$"""
        [
          {
            "id": "2-881",
            "idReadable": "MES-881",
            "summary": "Upgrade OPC-UA telemetry collector",
            "description": "Scheduled for shift handover",
            "updated": {{epochMs}},
            "tags": [ { "name": "cab-relevant" } ],
            "reporter": { "login": "mes.dev", "fullName": "MES Developer", "email": "mes.dev@corp.internal" },
            "customFields": [
              { "name": "State", "value": { "name": "Ready for Deployment" } }
            ]
          }
        ]
        """;

        using var factory = new SafeExternalHttpClientFactory(new StubHttpHandler(_ => JsonOk(payload)));
        var source = new YouTrackChangeSource(factory);
        var ctx = BuildContext(
            ExternalProviderType.YouTrack,
            "https://youtrack.corp.internal",
            ExternalAuthMode.BearerToken,
            scope: "MES, ERP");

        var query = YouTrackChangeSource.BuildQuery("MES, ERP", ctx.CutoffUtc);
        Assert.Contains("project: {MES}, {ERP}", query, StringComparison.Ordinal);

        var outcome = await source.FetchItemsAsync(ctx);
        Assert.True(outcome.Success);
        var issue = Assert.Single(outcome.Items);
        Assert.Equal("MES-881", issue.DisplayKey);
        Assert.Equal("https://youtrack.corp.internal/issue/MES-881", issue.WebUrl);
        Assert.Equal("YouTrack: Ready for Deployment", issue.ExternalStatus);
        Assert.Equal("mes.dev@corp.internal", issue.AuthorEmail);
        Assert.Contains("cab-relevant", issue.Labels);
    }

    [Fact]
    public async Task OpenProjectChangeSource_DefaultsBasicUsernameToApikey_AndParsesHalWorkPackages()
    {
        const string halPayload = """
        {
          "_type": "WorkPackageCollection",
          "_embedded": {
            "elements": [
              {
                "id": 742,
                "subject": "[CAB:INFRA] Replace core switch transceiver",
                "description": {
                  "format": "markdown",
                  "raw": "Redundant uplink stays active during swap."
                },
                "updatedAt": "2026-12-18T14:15:00Z",
                "_links": {
                  "status": { "title": "Scheduled" },
                  "type": { "title": "Change" },
                  "category": { "title": "cab-relevant" },
                  "author": { "title": "Network Lead" }
                },
                "_embedded": {
                  "author": { "email": "netlead@corp.internal", "login": "netlead" }
                }
              }
            ]
          }
        }
        """;

        string? basicDecodedUser = null;
        using var factory = new SafeExternalHttpClientFactory(new StubHttpHandler(req =>
        {
            var param = req.Headers.Authorization?.Parameter;
            if (!string.IsNullOrEmpty(param))
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(param));
                basicDecodedUser = decoded.Split(':')[0];
            }

            return JsonOk(halPayload);
        }));

        var source = new OpenProjectChangeSource(factory);
        var ctx = BuildContext(
            ExternalProviderType.OpenProject,
            "https://openproject.corp.internal",
            ExternalAuthMode.BasicCredentials,
            username: "", // Should default automatically to "apikey"
            scope: "infra-ops");

        var outcome = await source.FetchItemsAsync(ctx);

        Assert.True(outcome.Success);
        Assert.Equal("apikey", basicDecodedUser);
        var wp = Assert.Single(outcome.Items);
        Assert.Equal("WP-742", wp.DisplayKey);
        Assert.Equal("https://openproject.corp.internal/work_packages/742", wp.WebUrl);
        Assert.Equal("OpenProject: Scheduled", wp.ExternalStatus);
        Assert.Equal("netlead@corp.internal", wp.AuthorEmail);
        Assert.Contains("Change", wp.Labels);
        Assert.Contains("cab-relevant", wp.Labels);
    }

    private static ExternalConnectionContext BuildContext(
        ExternalProviderType provider,
        string baseUrl,
        ExternalAuthMode authMode,
        string username = "",
        string scope = "")
        => new(
            IntegrationId: Guid.NewGuid(),
            Name: "Test Connection",
            ProviderType: provider,
            BaseUrl: baseUrl,
            AuthMode: authMode,
            AuthUsername: username,
            PlaintextToken: "test-token-12345678",
            ScopeFilter: scope,
            LabelMarkers: ["cab-relevant"],
            TitleMarkers: ["[CAB]"],
            BodyMarkers: ["[x] CAB-relevant"],
            LookbackDays: 14,
            IncludeDraftPullRequests: false,
            CutoffUtc: new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc),
            MaxResults: 50);

    private static HttpResponseMessage JsonOk(string json)
        => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}

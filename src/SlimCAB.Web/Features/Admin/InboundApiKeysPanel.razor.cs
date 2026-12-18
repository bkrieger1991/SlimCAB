using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using MudBlazor;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Catalog;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Web.Features.Admin;

public partial class InboundApiKeysPanel
{
    [Inject] private InboundIntegrationService InboundService { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;

    [Parameter] public CurrentUserInfo? CurrentUser { get; set; }
    [Parameter] public IReadOnlyList<TeamDto> Teams { get; set; } = [];
    [Parameter] public IReadOnlyList<SystemDto> Systems { get; set; } = [];
    [Parameter] public EventCallback OnAuditTrailModified { get; set; }

    private IReadOnlyList<InboundApiKeyDto> _keys = [];
    private string _keyName = string.Empty;
    private IntegrationImportMode _importMode = IntegrationImportMode.Draft;
    private ChangeCategory _defaultCategory = ChangeCategory.Normal;
    private Guid? _defaultSystemId;
    private Guid? _defaultTeamId;
    private DateTime? _expiresDate;
    private bool _creating;
    private string? _justCreatedKey;

    protected override async Task OnInitializedAsync()
    {
        await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        _keys = await InboundService.GetKeysAsync(includeRevoked: true);
    }

    private async Task CreateKeyAsync()
    {
        if (CurrentUser is null)
        {
            return;
        }

        _creating = true;
        try
        {
            DateTime? expiresUtc = _expiresDate.HasValue
                ? DateTime.SpecifyKind(_expiresDate.Value.Date.AddDays(1).AddSeconds(-1), DateTimeKind.Utc)
                : null;

            var result = await InboundService.CreateKeyAsync(
                new CreateInboundApiKeyRequest(
                    _keyName,
                    _importMode,
                    _defaultCategory,
                    _defaultTeamId,
                    _defaultSystemId,
                    expiresUtc),
                CurrentUser);

            if (!result.Success)
            {
                Snackbar.Add(result.Error ?? "Could not create inbound API key.", Severity.Warning);
                return;
            }

            _justCreatedKey = result.OneTimePlaintextKey;
            _keyName = string.Empty;
            _expiresDate = null;
            await ReloadAsync();
            await OnAuditTrailModified.InvokeAsync();
            Snackbar.Add("Inbound API key generated. Copy it now before leaving this page.", Severity.Success);
        }
        finally
        {
            _creating = false;
        }
    }

    private async Task RevokeKeyAsync(InboundApiKeyDto item)
    {
        if (CurrentUser is null)
        {
            return;
        }

        var (ok, error) = await InboundService.RevokeKeyAsync(item.Id, CurrentUser);
        if (!ok)
        {
            Snackbar.Add(error ?? "Could not revoke API key.", Severity.Warning);
            return;
        }

        await ReloadAsync();
        await OnAuditTrailModified.InvokeAsync();
        Snackbar.Add($"Inbound API key '{item.Name}' revoked.", Severity.Info);
    }

    private void DismissCreatedKey()
    {
        _justCreatedKey = null;
    }

    private async Task CopyKeyAsync()
    {
        if (string.IsNullOrEmpty(_justCreatedKey))
        {
            return;
        }

        await JS.InvokeVoidAsync("slimCab.copyText", _justCreatedKey);
        Snackbar.Add("API key copied to clipboard.", Severity.Info);
    }

    private async Task CopyCurlExampleAsync()
    {
        if (string.IsNullOrEmpty(_justCreatedKey))
        {
            return;
        }

        await JS.InvokeVoidAsync("slimCab.copyText", BuildCurlExample(_justCreatedKey));
        Snackbar.Add("curl snippet copied to clipboard.", Severity.Info);
    }

    private string BuildCurlExample(string apiKey)
    {
        var endpoint = $"{Navigation.BaseUri.TrimEnd('/')}/api/integrations/ingest";
        return
            $"curl -X POST \"{endpoint}\" \\\n" +
            $"  -H \"Authorization: Bearer {apiKey}\" \\\n" +
            "  -H \"Content-Type: application/json\" \\\n" +
            "  -d '{\n" +
            "    \"externalId\": \"deploy-2026-001\",\n" +
            "    \"displayKey\": \"erp-api#142\",\n" +
            "    \"title\": \"Deploy ERP Service v2.4\",\n" +
            "    \"summary\": \"Tested on staging\",\n" +
            "    \"referenceUrl\": \"https://git.internal/erp/pipelines/142\",\n" +
            "    \"teamCode\": \"ERP\",\n" +
            "    \"systemCodes\": [\"ERP-CORE\"]\n" +
            "  }'";
    }

    private static Color GetKeyStatusColor(InboundApiKeyDto item)
    {
        if (!item.IsActive) return Color.Default;
        if (item.ExpiresAtUtc.HasValue && item.ExpiresAtUtc.Value <= DateTime.UtcNow) return Color.Warning;
        return Color.Success;
    }

    private static string GetKeyStatusText(InboundApiKeyDto item)
    {
        if (!item.IsActive) return "Revoked";
        if (item.ExpiresAtUtc.HasValue && item.ExpiresAtUtc.Value <= DateTime.UtcNow) return "Expired";
        return "Active";
    }
}

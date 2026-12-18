using Microsoft.AspNetCore.Components;
using MudBlazor;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Catalog;
using SlimCAB.Application.Features.Integrations;
using SlimCAB.Domain.Enums;
using SlimCAB.Web.Services;

namespace SlimCAB.Web.Features.Admin;

public partial class IntegrationsSettingsPanel
{
    [Inject] private ExternalIntegrationAdminService AdminService { get; set; } = default!;
    [Inject] private ExternalIntegrationSyncService SyncService { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;
    [Inject] private AppStateNotifier AppState { get; set; } = default!;

    [Parameter] public CurrentUserInfo? CurrentUser { get; set; }
    [Parameter] public IReadOnlyList<TeamDto> Teams { get; set; } = [];
    [Parameter] public IReadOnlyList<SystemDto> Systems { get; set; } = [];
    [Parameter] public EventCallback OnAuditTrailModified { get; set; }

    private IReadOnlyList<ExternalIntegrationDto> _integrations = [];

    private Guid? _editingId;
    private bool _editingHasStoredToken;
    private string _editingMaskedToken = string.Empty;

    private ExternalProviderType _providerType = ExternalProviderType.GitHub;
    private string _name = string.Empty;
    private string _baseUrl = "https://api.github.com";
    private ExternalAuthMode _authMode = ExternalAuthMode.BearerToken;
    private string _authUsername = string.Empty;
    private string _tokenInput = string.Empty;
    private string _scopeFilter = string.Empty;
    private string _labelMarkersCsv = "cab-relevant";
    private string _titleMarkersCsv = "[CAB]";
    private string _bodyMarkersCsv = "[x] CAB-relevant";
    private int _lookbackDays = 14;
    private int _pollingIntervalMinutes = 15;
    private bool _includeDraftPrs;
    private IntegrationImportMode _importMode = IntegrationImportMode.Draft;
    private ChangeCategory _defaultCategory = ChangeCategory.Normal;
    private Guid? _defaultSystemId;
    private Guid? _defaultTeamId;
    private bool _isActive = true;

    private bool _previewLoading;
    private bool _saving;
    private Guid? _syncingId;
    private ExternalPreviewResultDto? _previewResult;

    private bool _testingOrSaving => _previewLoading || _saving;

    protected override async Task OnInitializedAsync()
    {
        await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        _integrations = await AdminService.GetIntegrationsAsync(includeInactive: true);
    }

    private void OnProviderChanged(ExternalProviderType provider)
    {
        _providerType = provider;
        _previewResult = null;

        if (!_editingId.HasValue)
        {
            (_baseUrl, _authMode, _authUsername) = provider switch
            {
                ExternalProviderType.GitHub => ("https://api.github.com", ExternalAuthMode.BearerToken, string.Empty),
                ExternalProviderType.GitLab => ("https://gitlab.com", ExternalAuthMode.BearerToken, string.Empty),
                ExternalProviderType.AzureDevOps => ("https://dev.azure.com/your-org", ExternalAuthMode.BasicCredentials, string.Empty),
                ExternalProviderType.Jira => ("https://your-domain.atlassian.net", ExternalAuthMode.BasicCredentials, string.Empty),
                ExternalProviderType.Bitbucket => ("https://api.bitbucket.org", ExternalAuthMode.BearerToken, string.Empty),
                ExternalProviderType.YouTrack => ("https://your-org.youtrack.cloud", ExternalAuthMode.BearerToken, string.Empty),
                ExternalProviderType.OpenProject => ("https://your-org.openproject.com", ExternalAuthMode.BasicCredentials, "apikey"),
                _ => (_baseUrl, _authMode, string.Empty)
            };

            if (provider == ExternalProviderType.Bitbucket)
            {
                _labelMarkersCsv = string.Empty;
            }
            else if (string.IsNullOrWhiteSpace(_labelMarkersCsv))
            {
                _labelMarkersCsv = "cab-relevant";
            }
        }
    }

    private async Task TestAndPreviewAsync()
    {
        if (CurrentUser is null)
        {
            return;
        }

        _previewLoading = true;
        _previewResult = null;
        try
        {
            _previewResult = await SyncService.TestAndPreviewAsync(
                new PreviewExternalIntegrationRequest(
                    _editingId,
                    _name,
                    _providerType,
                    _baseUrl,
                    _authMode,
                    _authUsername,
                    _tokenInput,
                    _scopeFilter,
                    _labelMarkersCsv,
                    _titleMarkersCsv,
                    _bodyMarkersCsv,
                    _lookbackDays,
                    _includeDraftPrs,
                    _importMode,
                    _defaultCategory,
                    _defaultTeamId,
                    _defaultSystemId),
                CurrentUser);
        }
        finally
        {
            _previewLoading = false;
        }
    }

    private async Task SaveAsync()
    {
        if (CurrentUser is null)
        {
            return;
        }

        _saving = true;
        try
        {
            var isEdit = _editingId.HasValue;
            var (ok, _, error) = await AdminService.UpsertAsync(
                new UpsertExternalIntegrationRequest(
                    _editingId,
                    _name,
                    _providerType,
                    _baseUrl,
                    _authMode,
                    _authUsername,
                    _tokenInput,
                    _scopeFilter,
                    _labelMarkersCsv,
                    _titleMarkersCsv,
                    _bodyMarkersCsv,
                    _lookbackDays,
                    _includeDraftPrs,
                    _importMode,
                    _defaultCategory,
                    _defaultTeamId,
                    _defaultSystemId,
                    _pollingIntervalMinutes,
                    _isActive),
                CurrentUser);

            if (!ok)
            {
                Snackbar.Add(error ?? "Could not save external integration.", Severity.Warning);
                return;
            }

            ResetForm();
            await ReloadAsync();
            await OnAuditTrailModified.InvokeAsync();
            AppState.NotifyChangesModified();
            Snackbar.Add(isEdit ? "Integration updated." : "Integration added.", Severity.Success);
        }
        finally
        {
            _saving = false;
        }
    }

    private void EditIntegration(ExternalIntegrationDto item)
    {
        _editingId = item.Id;
        _editingHasStoredToken = item.HasStoredToken;
        _editingMaskedToken = item.MaskedTokenHint;

        _providerType = item.ProviderType;
        _name = item.Name;
        _baseUrl = item.BaseUrl;
        _authMode = item.AuthMode;
        _authUsername = item.AuthUsername;
        _tokenInput = string.Empty; // Never populate secret back into input field
        _scopeFilter = item.ScopeFilter;
        _labelMarkersCsv = item.LabelMarkersCsv;
        _titleMarkersCsv = item.TitleMarkersCsv;
        _bodyMarkersCsv = item.BodyMarkersCsv;
        _lookbackDays = item.LookbackDays;
        _pollingIntervalMinutes = item.PollingIntervalMinutes;
        _includeDraftPrs = item.IncludeDraftPullRequests;
        _importMode = item.ImportMode;
        _defaultCategory = item.DefaultCategory;
        _defaultSystemId = item.DefaultManagedSystemId;
        _defaultTeamId = item.DefaultTeamId;
        _isActive = item.IsActive;
        _previewResult = null;
    }

    private void ResetForm()
    {
        _editingId = null;
        _editingHasStoredToken = false;
        _editingMaskedToken = string.Empty;
        _providerType = ExternalProviderType.GitHub;
        _name = string.Empty;
        _baseUrl = "https://api.github.com";
        _authMode = ExternalAuthMode.BearerToken;
        _authUsername = string.Empty;
        _tokenInput = string.Empty;
        _scopeFilter = string.Empty;
        _labelMarkersCsv = "cab-relevant";
        _titleMarkersCsv = "[CAB]";
        _bodyMarkersCsv = "[x] CAB-relevant";
        _lookbackDays = 14;
        _pollingIntervalMinutes = 15;
        _includeDraftPrs = false;
        _importMode = IntegrationImportMode.Draft;
        _defaultCategory = ChangeCategory.Normal;
        _defaultSystemId = null;
        _defaultTeamId = null;
        _isActive = true;
        _previewResult = null;
    }

    private async Task SyncSingleAsync(ExternalIntegrationDto item)
    {
        if (CurrentUser is null)
        {
            return;
        }

        _syncingId = item.Id;
        try
        {
            var result = await SyncService.SyncConnectionAsync(
                item.Id,
                CurrentUser,
                isManualTrigger: true,
                bypassCooldown: true);

            await ReloadAsync();
            await OnAuditTrailModified.InvokeAsync();
            if (result.ImportedCount > 0 || result.UpdatedStatusCount > 0)
            {
                AppState.NotifyChangesModified();
            }

            Snackbar.Add(result.Message, result.Succeeded ? Severity.Success : Severity.Error);
        }
        finally
        {
            _syncingId = null;
        }
    }

    private async Task ResumeAsync(ExternalIntegrationDto item)
    {
        if (CurrentUser is null)
        {
            return;
        }

        var (ok, error) = await AdminService.ResumeAutoPausedAsync(item.Id, CurrentUser);
        if (!ok)
        {
            Snackbar.Add(error ?? "Could not resume integration.", Severity.Warning);
            return;
        }

        await ReloadAsync();
        await OnAuditTrailModified.InvokeAsync();
        Snackbar.Add("Auto-pause cleared. Verify credentials with 'Test Connection' or run 'Sync Now'.", Severity.Info);
    }

    private async Task ArchiveAsync(ExternalIntegrationDto item)
    {
        if (CurrentUser is null)
        {
            return;
        }

        var (ok, error) = await AdminService.ArchiveAsync(item.Id, CurrentUser);
        if (!ok)
        {
            Snackbar.Add(error ?? "Could not archive integration.", Severity.Warning);
            return;
        }

        if (_editingId == item.Id)
        {
            ResetForm();
        }

        await ReloadAsync();
        await OnAuditTrailModified.InvokeAsync();
        AppState.NotifyChangesModified();
        Snackbar.Add("Integration archived.", Severity.Info);
    }

    private static bool IsTicketProvider(ExternalProviderType provider)
        => provider is ExternalProviderType.Jira or ExternalProviderType.YouTrack or ExternalProviderType.OpenProject;

    private static string GetMinimalScopeGuidance(ExternalProviderType provider) => provider switch
    {
        ExternalProviderType.GitHub =>
            "Minimal Read-Only Token Scope (TISAX): Use a fine-grained GitHub PAT with 'Pull requests: Read-only' and 'Metadata: Read-only' (Bearer Token). For GitHub Enterprise Server, enter your instance URL (for example, https://github.corp.internal).",
        ExternalProviderType.GitLab =>
            "Minimal Read-Only Token Scope (TISAX): Use a GitLab Personal, Group, or Project Access Token restricted to 'read_api' scope (Bearer Token). Supports gitlab.com and self-hosted GitLab CE/EE.",
        ExternalProviderType.AzureDevOps =>
            "Minimal Read-Only Token Scope (TISAX): Use an Azure DevOps PAT restricted to 'Code: Read' only with Basic authentication (leave Username blank for PATs). Supports dev.azure.com/{org} and self-hosted Azure DevOps Server collections.",
        ExternalProviderType.Jira =>
            "Minimal Read-Only Token Scope (TISAX): For Jira Cloud (*.atlassian.net), use Basic authentication (service user email + API token). For self-hosted Jira Data Center, use Bearer Token (PAT) with read-only 'Browse Projects' permission.",
        ExternalProviderType.Bitbucket =>
            "Minimal Read-Only Token Scope (TISAX): Use a Repository/Project/Workspace Access Token (Bearer Token) or Bitbucket Cloud App Password (Basic: username + app password) limited to 'Pull requests: Read'.",
        ExternalProviderType.YouTrack =>
            "Minimal Read-Only Token Scope (TISAX): Use a YouTrack Permanent Token ('perm:...') for a read-only observer account (Bearer Token). Supports *.youtrack.cloud and self-hosted YouTrack Server.",
        ExternalProviderType.OpenProject =>
            "Minimal Read-Only Token Scope (TISAX): Use an OpenProject API token with Basic authentication (Username 'apikey' + token) for a read-only member account, or OAuth2 Bearer Token.",
        _ => "Use a dedicated read-only API token."
    };

    private static string GetBaseUrlPlaceholder(ExternalProviderType provider) => provider switch
    {
        ExternalProviderType.GitHub => "https://api.github.com or https://github.corp.internal",
        ExternalProviderType.GitLab => "https://gitlab.com or https://gitlab.corp.internal",
        ExternalProviderType.AzureDevOps => "https://dev.azure.com/my-org or https://tfs.corp.internal/tfs/DefaultCollection",
        ExternalProviderType.Jira => "https://company.atlassian.net or https://jira.corp.internal",
        ExternalProviderType.Bitbucket => "https://api.bitbucket.org or https://bitbucket.corp.internal",
        ExternalProviderType.YouTrack => "https://company.youtrack.cloud or https://youtrack.corp.internal",
        ExternalProviderType.OpenProject => "https://company.openproject.com or https://openproject.corp.internal",
        _ => "https://"
    };

    private static string GetUsernamePlaceholder(ExternalProviderType provider) => provider switch
    {
        ExternalProviderType.AzureDevOps => "Leave blank for PAT",
        ExternalProviderType.Jira => "svc-cab@company.com (Jira Cloud)",
        ExternalProviderType.Bitbucket => "bitbucket-username (App Password)",
        ExternalProviderType.OpenProject => "apikey",
        _ => "Optional username"
    };

    private static string GetScopeLabel(ExternalProviderType provider) => provider switch
    {
        ExternalProviderType.GitHub => "Scope Filter (Org / Owner or owner/repo list)",
        ExternalProviderType.GitLab => "Scope Filter (Group or namespace/project list)",
        ExternalProviderType.AzureDevOps => "Scope Filter (Optional Project or Project/Repo list)",
        ExternalProviderType.Jira => "Scope Filter (Project keys or base JQL)",
        ExternalProviderType.Bitbucket => "Scope Filter (workspace/repo or PROJECT/repo list)",
        ExternalProviderType.YouTrack => "Scope Filter (Project short names or YouTrack search query)",
        ExternalProviderType.OpenProject => "Scope Filter (Optional project identifiers, comma-separated)",
        _ => "Scope Filter"
    };

    private static string GetScopePlaceholder(ExternalProviderType provider) => provider switch
    {
        ExternalProviderType.GitHub => "my-org or my-org/erp-api, my-org/mes-core",
        ExternalProviderType.GitLab => "my-group or my-group/erp-api, my-group/subgroup",
        ExternalProviderType.AzureDevOps => "ERP, MES/mes-core (leave blank for all projects)",
        ExternalProviderType.Jira => "ERP, MES or project = ERP AND issuetype = Change",
        ExternalProviderType.Bitbucket => "my-workspace/erp-api or ERP/erp-api",
        ExternalProviderType.YouTrack => "ERP, MES or #ERP Type: Change State: -Canceled",
        ExternalProviderType.OpenProject => "erp-platform, mes-ops (leave blank for all projects)",
        _ => string.Empty
    };

    private static Color GetSyncOutcomeColor(ExternalIntegrationDto item)
    {
        if (!item.IsActive) return Color.Default;
        if (item.IsAutoPaused || item.LastSyncOutcome == IntegrationSyncOutcome.AutoPausedAuthError) return Color.Error;
        return item.LastSyncOutcome switch
        {
            IntegrationSyncOutcome.Succeeded => Color.Success,
            IntegrationSyncOutcome.PartialWarning => Color.Warning,
            IntegrationSyncOutcome.Failed => Color.Error,
            _ => Color.Default
        };
    }

    private static string GetSyncOutcomeLabel(ExternalIntegrationDto item)
    {
        if (item.IsAutoPaused) return "Auto-Paused (Auth)";
        return item.LastSyncOutcome switch
        {
            IntegrationSyncOutcome.NeverRun => "Never Synced",
            IntegrationSyncOutcome.Succeeded => $"OK (+{item.LastSyncImportedCount})",
            IntegrationSyncOutcome.PartialWarning => "Warning",
            IntegrationSyncOutcome.Failed => "Failed",
            IntegrationSyncOutcome.AutoPausedAuthError => "Auto-Paused (Auth)",
            _ => item.LastSyncOutcome.ToString()
        };
    }
}

using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using MudBlazor;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.CabMeeting;
using SlimCAB.Application.Features.Catalog;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Domain.Enums;
using SlimCAB.Domain.Services;
using SlimCAB.Web.Services;

namespace SlimCAB.Web.Features.CabMeeting;

public partial class CabMeetingPage
{
    private static readonly string[] StandardConditions =
    [
        "Notify Shift Lead",
        "Coordinate with Dependent Team",
        "Confirm Maintenance Window",
        "Verify Backup Before Start"
    ];

    [Inject] private CabMeetingService CabMeetingService { get; set; } = default!;
    [Inject] private ChangeQueryService ChangeQueryService { get; set; } = default!;
    [Inject] private CatalogService CatalogService { get; set; } = default!;
    [Inject] private IMeetingSyncService SyncService { get; set; } = default!;
    [Inject] private ICurrentUserAccessor CurrentUserAccessor { get; set; } = default!;
    [Inject] private IOptions<SecurityOptions> SecurityOptionsAccessor { get; set; } = default!;
    [Inject] private IOptions<ChangeSchedulingOptions> SchedulingOptionsAccessor { get; set; } = default!;
    [Inject] private ISnackbar Snackbar { get; set; } = default!;
    [Inject] private IJSRuntime JS { get; set; } = default!;
    [Inject] private AppStateNotifier AppState { get; set; } = default!;

    private CurrentUserInfo? _currentUser;
    private bool _isModerator;
    private CabMeetingDetailDto? _activeMeeting;
    private CabMeetingPreviewDto? _preview;
    private IReadOnlyList<CabMeetingSummaryDto> _pastMeetings = [];
    private IReadOnlyList<TeamDto> _allTeams = [];
    private IReadOnlyList<DetectedConflict> _focusedConflicts = [];
    private CabMeetingDetailDto? _viewingMinutes;

    private int _startTimeboxSeconds = 90;
    private bool _groupByTeam;

    private HashSet<string> _selectedConditions = new(StringComparer.OrdinalIgnoreCase);
    private string _moderatorNotes = string.Empty;
    private IReadOnlyCollection<string> _clarificationTeams = new HashSet<string>();
    private bool _showParkingLot;
    private bool _showCloseDialog;
    private bool _showConditionsPanel;
    private string _closingNotes = string.Empty;

    private int _elapsedSeconds;
    private bool _timerPaused;
    private System.Threading.Timer? _timer;
    private DotNetObjectReference<CabMeetingPage>? _dotNetRef;
    private bool _shortcutsRegistered;

    private CabMeetingItemDto? _focusedItem =>
        _activeMeeting?.Items.FirstOrDefault(i => i.Id == _activeMeeting.CurrentItemId)
        ?? _activeMeeting?.Items.FirstOrDefault();

    private int _focusedIndex =>
        _activeMeeting is null || _focusedItem is null
            ? -1
            : _activeMeeting.Items.ToList().FindIndex(i => i.Id == _focusedItem.Id);

    private CabMeetingItemDto? _upNextItem =>
        _activeMeeting is not null && _focusedIndex >= 0 && _focusedIndex + 1 < _activeMeeting.Items.Count
            ? _activeMeeting.Items[_focusedIndex + 1]
            : null;

    private int _reviewedCount =>
        _activeMeeting?.Items.Count(i => i.Decision != CabItemDecision.Pending) ?? 0;

    private int _unflaggedStandardPendingCount =>
        _activeMeeting?.Items.Count(i =>
            i.Section == CabAgendaSections.ForInformationOnly
            && i.Decision == CabItemDecision.Pending
            && !i.Change.DiscussionRequested) ?? 0;

    private bool _isSelfApprovalBlocked =>
        SecurityOptionsAccessor.Value.EnforceFourEyesPrinciple
        && _focusedItem is not null
        && _currentUser is not null
        && _focusedItem.Change.Category != ChangeCategory.Standard
        && _focusedItem.Section != CabAgendaSections.PendingOutcomes
        && _focusedItem.Change.CreatedByUserId == _currentUser.UserId;

    private double TimeboxPercent =>
        _activeMeeting is null || _activeMeeting.TimeboxSecondsPerItem <= 0
            ? 0
            : Math.Min(100, (_elapsedSeconds * 100.0) / _activeMeeting.TimeboxSecondsPerItem);

    private Color TimeboxColor => TimeboxPercent switch
    {
        >= 100 => Color.Error,
        >= 80 => Color.Warning,
        _ => Color.Primary
    };

    protected override async Task OnInitializedAsync()
    {
        _currentUser = await CurrentUserAccessor.GetCurrentUserAsync();
        _isModerator = _currentUser?.Role is UserRole.Moderator or UserRole.Admin;
        _allTeams = await CatalogService.GetTeamsAsync();

        SyncService.OnMeetingChanged += HandleMeetingSyncEvent;
        AppState.OnChangesModified += HandleChangesModified;
        await LoadStateAsync();
    }

    private void HandleChangesModified()
        => _ = InvokeAsync(async () =>
        {
            await LoadStateAsync();
            StateHasChanged();
        });

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_activeMeeting is not null && _isModerator && !_shortcutsRegistered)
        {
            _dotNetRef ??= DotNetObjectReference.Create(this);
            await JS.InvokeVoidAsync("slimCab.registerMeetingShortcuts", _dotNetRef);
            _shortcutsRegistered = true;
        }
        else if (_activeMeeting is null && _shortcutsRegistered)
        {
            await JS.InvokeVoidAsync("slimCab.unregisterMeetingShortcuts");
            _shortcutsRegistered = false;
        }
    }

    private async Task LoadStateAsync()
    {
        _activeMeeting = await CabMeetingService.GetActiveMeetingAsync();
        if (_activeMeeting is not null)
        {
            _preview = null;
            await LoadFocusedConflictsAsync();
            EnsureTimerRunning();
        }
        else
        {
            StopTimer();
            _preview = await CabMeetingService.GetUpcomingAgendaPreviewAsync(_groupByTeam);
            _pastMeetings = await CabMeetingService.GetPastMeetingsAsync();
        }
    }

    private async Task LoadFocusedConflictsAsync()
    {
        if (_focusedItem is null)
        {
            _focusedConflicts = [];
            return;
        }

        var detail = await ChangeQueryService.GetDetailAsync(_focusedItem.ChangeRequestId);
        _focusedConflicts = detail?.CurrentConflicts ?? [];
    }

    private void EnsureTimerRunning()
    {
        if (_timer is not null) return;
        _timer = new System.Threading.Timer(_ =>
        {
            if (!_timerPaused)
            {
                _elapsedSeconds++;
                _ = InvokeAsync(StateHasChanged);
            }
        }, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    private void StopTimer()
    {
        _timer?.Dispose();
        _timer = null;
        _elapsedSeconds = 0;
    }

    private void HandleMeetingSyncEvent(MeetingSyncEvent syncEvent)
    {
        _ = InvokeAsync(async () =>
        {
            var previousFocusId = _activeMeeting?.CurrentItemId;
            await LoadStateAsync();
            if (_activeMeeting?.CurrentItemId != previousFocusId)
            {
                _elapsedSeconds = 0;
                _selectedConditions.Clear();
                _moderatorNotes = string.Empty;
            }
            StateHasChanged();
        });
    }

    private async Task OnGroupByTeamChangedAsync(bool value)
    {
        _groupByTeam = value;
        if (_activeMeeting is null)
        {
            _preview = await CabMeetingService.GetUpcomingAgendaPreviewAsync(_groupByTeam);
        }
    }

    private async Task StartMeetingAsync()
    {
        if (_currentUser is null) return;
        await CabMeetingService.StartMeetingAsync(_startTimeboxSeconds, _groupByTeam, _currentUser);
        await LoadStateAsync();
        Snackbar.Add("CAB meeting started.", Severity.Success);
    }

    private async Task JumpToItemAsync(Guid itemId)
    {
        if (_activeMeeting is null) return;
        _elapsedSeconds = 0;
        _selectedConditions.Clear();
        _moderatorNotes = string.Empty;
        await CabMeetingService.SetCurrentItemAsync(_activeMeeting.Id, itemId);
    }

    private async Task MoveNextAsync()
    {
        if (_activeMeeting is null || _focusedIndex < 0 || _focusedIndex + 1 >= _activeMeeting.Items.Count) return;
        await JumpToItemAsync(_activeMeeting.Items[_focusedIndex + 1].Id);
    }

    private async Task MovePreviousAsync()
    {
        if (_activeMeeting is null || _focusedIndex <= 0) return;
        await JumpToItemAsync(_activeMeeting.Items[_focusedIndex - 1].Id);
    }

    private async Task RecordDecisionAsync(CabItemDecision decision)
    {
        if (_activeMeeting is null || _focusedItem is null || _currentUser is null) return;

        var result = await CabMeetingService.RecordDecisionAsync(
            new RecordCabDecisionRequest(
                _activeMeeting.Id,
                _focusedItem.Id,
                decision,
                _selectedConditions.ToList(),
                _moderatorNotes,
                []),
            _currentUser);

        if (!result.Success)
        {
            Snackbar.Add(result.Error ?? "Could not record decision.", Severity.Warning);
            return;
        }

        _elapsedSeconds = 0;
        _selectedConditions.Clear();
        _moderatorNotes = string.Empty;
    }

    private async Task ConfirmParkingLotAsync()
    {
        if (_activeMeeting is null || _focusedItem is null || _currentUser is null) return;
        await CabMeetingService.RecordDecisionAsync(
            new RecordCabDecisionRequest(
                _activeMeeting.Id,
                _focusedItem.Id,
                CabItemDecision.NeedsClarification,
                [],
                _moderatorNotes,
                _clarificationTeams.ToList()),
            _currentUser);

        _showParkingLot = false;
        _clarificationTeams = new HashSet<string>();
        _moderatorNotes = string.Empty;
        _elapsedSeconds = 0;
    }

    private async Task ApproveRemainingStandardAsync()
    {
        if (_activeMeeting is null || _currentUser is null) return;
        var count = await CabMeetingService.ApproveRemainingStandardAsync(_activeMeeting.Id, _currentUser);
        Snackbar.Add($"Approved {count} standard change(s).", Severity.Success);
    }

    private async Task ToggleDiscussionLiveAsync(Guid changeId)
    {
        if (_activeMeeting is null || _currentUser is null) return;
        await CabMeetingService.ToggleDiscussionLiveAsync(_activeMeeting.Id, changeId, _currentUser);
    }

    private async Task ConfirmTeamNoChangesAsync(Guid teamId)
    {
        if (_activeMeeting is null) return;
        await CabMeetingService.ConfirmTeamNoChangesAsync(_activeMeeting.Id, teamId);
    }

    private async Task ConfirmCloseMeetingAsync()
    {
        if (_activeMeeting is null || _currentUser is null) return;
        var closed = await CabMeetingService.CloseMeetingAsync(_activeMeeting.Id, _closingNotes, _currentUser);
        _showCloseDialog = false;
        _closingNotes = string.Empty;
        _viewingMinutes = closed;
        await LoadStateAsync();
        Snackbar.Add("CAB meeting closed and minutes saved.", Severity.Success);
    }

    private async Task OpenPastMinutesAsync(Guid meetingId)
    {
        _viewingMinutes = await CabMeetingService.GetMeetingByIdAsync(meetingId);
    }

    private async Task CopyMinutesMarkdownAsync()
    {
        if (_viewingMinutes is null) return;
        await JS.InvokeVoidAsync("slimCab.copyText", _viewingMinutes.SummaryMarkdownSnapshot);
        Snackbar.Add("Markdown summary copied.", Severity.Info);
    }

    private async Task CopyMinutesPlainTextAsync()
    {
        if (_viewingMinutes is null) return;
        await JS.InvokeVoidAsync("slimCab.copyText", _viewingMinutes.SummaryPlainTextSnapshot);
        Snackbar.Add("Plain text summary copied.", Severity.Info);
    }

    private void ToggleCondition(string chip)
    {
        if (!_selectedConditions.Add(chip))
        {
            _selectedConditions.Remove(chip);
        }
    }

    private void ToggleTimerPause() => _timerPaused = !_timerPaused;

    private static string GetDecisionIcon(CabItemDecision decision) => decision switch
    {
        CabItemDecision.Approved => Icons.Material.Outlined.CheckCircle,
        CabItemDecision.NeedsClarification => Icons.Material.Outlined.QuestionAnswer,
        CabItemDecision.Deferred => Icons.Material.Outlined.EventRepeat,
        CabItemDecision.Rejected => Icons.Material.Outlined.Cancel,
        _ => Icons.Material.Outlined.Schedule
    };

    [JSInvokable]
    public async Task OnMeetingKeyPressed(string key)
    {
        if (!_isModerator || _activeMeeting is null || _showParkingLot || _showCloseDialog)
        {
            return;
        }

        switch (key)
        {
            case "ArrowRight":
            case "j":
            case "J":
                await MoveNextAsync();
                break;
            case "ArrowLeft":
            case "k":
            case "K":
                await MovePreviousAsync();
                break;
            case "a":
            case "A":
                await RecordDecisionAsync(CabItemDecision.Approved);
                break;
            case "c":
            case "C":
                _showParkingLot = true;
                StateHasChanged();
                break;
            case "d":
            case "D":
                await RecordDecisionAsync(CabItemDecision.Deferred);
                break;
            case "f":
            case "F":
                if (_focusedItem is not null)
                {
                    await ToggleDiscussionLiveAsync(_focusedItem.ChangeRequestId);
                }
                break;
            case " ":
                ToggleTimerPause();
                StateHasChanged();
                break;
        }
    }

    public async ValueTask DisposeAsync()
    {
        SyncService.OnMeetingChanged -= HandleMeetingSyncEvent;
        AppState.OnChangesModified -= HandleChangesModified;
        StopTimer();
        if (_shortcutsRegistered)
        {
            try
            {
                await JS.InvokeVoidAsync("slimCab.unregisterMeetingShortcuts");
            }
            catch
            {
                // Circuit already disconnected.
            }
        }
        _dotNetRef?.Dispose();
    }
}

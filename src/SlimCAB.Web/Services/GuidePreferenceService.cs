using Microsoft.JSInterop;

namespace SlimCAB.Web.Services;

/// <summary>
/// Manages per-user visibility of contextual guide tips persisted in browser storage.
/// </summary>
public sealed class GuidePreferenceService
{
    private string _storageKey = "slimcab_guides_default";
    private bool _initialized;

    public bool ShowGuides { get; private set; } = true;

    public event Action? OnChanged;

    public async Task InitializeAsync(IJSRuntime js, Guid? userId)
    {
        if (_initialized)
        {
            return;
        }

        _storageKey = userId.HasValue ? $"slimcab_guides_{userId.Value:N}" : "slimcab_guides_default";
        try
        {
            var raw = await js.InvokeAsync<string?>("slimCab.getPref", _storageKey);
            ShowGuides = !string.Equals(raw, "false", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            ShowGuides = true;
        }

        _initialized = true;
        OnChanged?.Invoke();
    }

    public async Task SetShowGuidesAsync(IJSRuntime js, bool enabled)
    {
        ShowGuides = enabled;
        _initialized = true;
        try
        {
            await js.InvokeVoidAsync("slimCab.setPref", _storageKey, enabled ? "true" : "false");
        }
        catch
        {
            // Ignore JS interop failures during circuit shutdown.
        }

        OnChanged?.Invoke();
    }
}

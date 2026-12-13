namespace SlimCAB.Web.Services;

/// <summary>
/// Scoped notification bus for propagating UI state refreshes across active Blazor components.
/// </summary>
public sealed class AppStateNotifier
{
    public event Action? OnChangesModified;
    public event Action? OnCatalogModified;

    public void NotifyChangesModified() => OnChangesModified?.Invoke();
    public void NotifyCatalogModified() => OnCatalogModified?.Invoke();
}

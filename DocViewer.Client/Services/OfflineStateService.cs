namespace DocViewer.Client.Services;

/// <summary>
/// App-level singleton that tracks:
///   • IsOfflineMode — the user-controlled "offline" toggle (prevents all network calls)
///   • NavigatorOnline — the real browser navigator.onLine status
/// Components subscribe to StateChanged and call StateHasChanged on receipt.
/// </summary>
public class OfflineStateService
{
    private bool _isOfflineMode;
    private bool _navigatorOnline = true;

    /// <summary>Whether the user has forced offline mode on (no network calls).</summary>
    public bool IsOfflineMode => _isOfflineMode;

    /// <summary>True when either forced offline OR the browser reports no network.</summary>
    public bool IsOffline => _isOfflineMode || !_navigatorOnline;

    /// <summary>Real browser navigator.onLine value.</summary>
    public bool NavigatorOnline => _navigatorOnline;

    public event Action? StateChanged;

    public event Action? DocumentCacheChanged;

    public void ToggleOfflineMode()
    {
        _isOfflineMode = !_isOfflineMode;
        StateChanged?.Invoke();
    }

    public void SetNavigatorOnline(bool online)
    {
        if (_navigatorOnline == online) return;
        _navigatorOnline = online;
        StateChanged?.Invoke();
    }

    public void NotifyDocumentCacheChanged() => DocumentCacheChanged?.Invoke();
}

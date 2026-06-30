using DocViewer.Domain;
using Microsoft.JSInterop;

namespace DocViewer.Client.Services;

public record PdfFetchResult(string ObjectUrl, bool FromCache);

/// <summary>
/// Singleton wrapper around the ES module wwwroot/js/offline.js.
/// Handles Cache Storage reads/writes and PDF blob-URL lifecycle.
/// </summary>
public sealed class OfflineJsInterop : IAsyncDisposable
{
    private readonly Lazy<Task<IJSObjectReference>> _module;

    public OfflineJsInterop(IJSRuntime js)
    {
        _module = new(() => js.InvokeAsync<IJSObjectReference>("import", "./js/offline.js").AsTask());
    }

    public async Task<IReadOnlyList<Collection>?> GetCollectionsAsync()
    {
        var m = await _module.Value;
        return await m.InvokeAsync<Collection[]?>("getCollections");
    }

    public async Task CacheCollectionsAsync(IReadOnlyList<Collection> collections)
    {
        var m = await _module.Value;
        await m.InvokeVoidAsync("cacheCollections", (object)collections);
    }

    public async Task<string?> TryGetPdfAsync(string docId)
    {
        var m = await _module.Value;
        return await m.InvokeAsync<string?>("tryGetPdf", docId);
    }

    public async Task<PdfFetchResult?> FetchAndCachePdfAsync(string docId)
    {
        var m = await _module.Value;
        return await m.InvokeAsync<PdfFetchResult?>("fetchAndCachePdf", docId);
    }

    /// <summary>
    /// Ensures the document's PDF is in Cache Storage for offline use without
    /// creating a blob URL. Returns true on success (cached or already present).
    /// </summary>
    public async Task<bool> CachePdfAsync(string docId)
    {
        var m = await _module.Value;
        return await m.InvokeAsync<bool>("cachePdf", docId);
    }

    public async Task<IReadOnlyList<string>> GetCachedDocumentIdsAsync()
    {
        var m = await _module.Value;
        return await m.InvokeAsync<string[]?>("listCachedDocumentIds") ?? [];
    }

    public async Task<int> ClearDocumentCacheAsync()
    {
        var m = await _module.Value;
        return await m.InvokeAsync<int>("clearDocumentCache");
    }

    public async Task RevokeObjectUrlAsync(string? url)
    {
        if (string.IsNullOrEmpty(url)) return;
        var m = await _module.Value;
        await m.InvokeVoidAsync("revokeObjectUrl", url);
    }

    public async Task<bool> IsOnlineAsync()
    {
        var m = await _module.Value;
        return await m.InvokeAsync<bool>("isOnline");
    }

    public async Task RegisterOnlineStatusAsync<T>(DotNetObjectReference<T> dotNetRef) where T : class
    {
        var m = await _module.Value;
        await m.InvokeVoidAsync("registerOnlineStatus", dotNetRef);
    }

    public async ValueTask DisposeAsync()
    {
        if (_module.IsValueCreated)
        {
            var m = await _module.Value;
            await m.DisposeAsync();
        }
    }
}

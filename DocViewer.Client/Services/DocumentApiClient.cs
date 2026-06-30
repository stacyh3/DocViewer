using System.Net.Http.Json;
using DocViewer.Domain;

namespace DocViewer.Client.Services;

/// <summary>
/// Typed HTTP client wrapping the DocViewer API.
/// Respects OfflineStateService: when offline, reads from Cache Storage only.
/// On successful network fetches, caches responses for later offline use.
/// </summary>
public class DocumentApiClient(
    HttpClient http,
    OfflineJsInterop jsInterop,
    OfflineStateService offline)
{
    public async Task<IReadOnlyList<Collection>> GetCollectionsAsync()
    {
        // Offline-mode: Cache Storage only, no network call.
        if (offline.IsOffline)
        {
            return await jsInterop.GetCollectionsAsync() ?? [];
        }

        // Online: try network first; on failure fall back to cache.
        try
        {
            var result = await http.GetFromJsonAsync<Collection[]>("/api/collections");
            if (result is { Length: > 0 })
            {
                await jsInterop.CacheCollectionsAsync(result);
                return result;
            }
        }
        catch
        {
            // Network unavailable — use cache fallback below.
        }

        return await jsInterop.GetCollectionsAsync() ?? [];
    }

    /// <summary>
    /// Returns a blob object URL for the given document ID.
    /// Offline-mode: checks Cache Storage only; returns null if not cached.
    /// Online: cache-first — returns from cache immediately if cached,
    ///         otherwise fetches from /api/documents/{id}/content and caches.
    /// </summary>
    public async Task<PdfFetchResult?> GetPdfAsync(string docId)
    {
        if (offline.IsOffline)
        {
            var url = await jsInterop.TryGetPdfAsync(docId);
            return url is null ? null : new PdfFetchResult(url, true);
        }

        var result = await jsInterop.FetchAndCachePdfAsync(docId);
        if (result is { FromCache: false })
            offline.NotifyDocumentCacheChanged();

        return result;
    }
}

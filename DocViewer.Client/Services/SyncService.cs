using DocViewer.Domain;

namespace DocViewer.Client.Services;

/// <summary>Outcome of a <see cref="SyncService.SyncAllAsync"/> run.</summary>
public record SyncResult(int Total, int Succeeded, int Failed, bool Skipped = false);

/// <summary>
/// Pre-caches every document PDF into Cache Storage so the whole library is
/// available offline. Triggered manually for now (a button); intended to become
/// a startup option later.
///
/// Components can subscribe to <see cref="StateChanged"/> to render live progress.
/// </summary>
public sealed class SyncService(
    DocumentApiClient apiClient,
    OfflineJsInterop jsInterop,
    OfflineStateService offline)
{
    /// <summary>True while a sync is in progress.</summary>
    public bool IsSyncing { get; private set; }

    /// <summary>Total number of documents discovered for the current/last run.</summary>
    public int Total { get; private set; }

    /// <summary>Documents successfully cached so far.</summary>
    public int Succeeded { get; private set; }

    /// <summary>Documents that failed to cache so far.</summary>
    public int Failed { get; private set; }

    /// <summary>Documents processed so far (succeeded + failed).</summary>
    public int Processed => Succeeded + Failed;

    /// <summary>Name of the document currently being cached, if any.</summary>
    public string? CurrentDocument { get; private set; }

    public event Action? StateChanged;

    /// <summary>
    /// Walks the full collection hierarchy and caches every document PDF.
    /// No-ops (returns <c>Skipped</c>) when offline or when a sync is already running.
    /// </summary>
    public async Task<SyncResult> SyncAllAsync(CancellationToken ct = default)
    {
        if (IsSyncing || offline.IsOffline)
            return new SyncResult(0, 0, 0, Skipped: true);

        IsSyncing = true;
        Total = Succeeded = Failed = 0;
        CurrentDocument = null;
        StateChanged?.Invoke();

        try
        {
            var collections = await apiClient.GetCollectionsAsync();
            var documents = Flatten(collections).ToList();
            Total = documents.Count;
            StateChanged?.Invoke();

            foreach (var doc in documents)
            {
                ct.ThrowIfCancellationRequested();

                CurrentDocument = doc.Name;
                StateChanged?.Invoke();

                var ok = await jsInterop.CachePdfAsync(doc.Id);
                if (ok)
                {
                    Succeeded++;
                    offline.NotifyDocumentCacheChanged();
                }
                else
                {
                    Failed++;
                }

                StateChanged?.Invoke();
            }

            return new SyncResult(Total, Succeeded, Failed);
        }
        finally
        {
            IsSyncing = false;
            CurrentDocument = null;
            StateChanged?.Invoke();
        }
    }

    /// <summary>Yields every <see cref="DocumentItem"/> across collections, chapters and subchapters.</summary>
    private static IEnumerable<DocumentItem> Flatten(IReadOnlyList<Collection> collections)
    {
        foreach (var collection in collections)
        {
            foreach (var doc in collection.Documents)
                yield return doc;

            foreach (var chapter in collection.Chapters)
            {
                foreach (var doc in chapter.Documents)
                    yield return doc;

                foreach (var subchapter in chapter.Subchapters)
                    foreach (var doc in subchapter.Documents)
                        yield return doc;
            }
        }
    }
}

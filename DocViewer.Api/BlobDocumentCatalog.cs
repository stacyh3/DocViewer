using Azure.Storage.Blobs;
using DocViewer.Domain;
using System.Text;

namespace DocViewer.Api;

/// <summary>
/// Production IDocumentCatalog backed by Azure Blob Storage / Azurite.
/// Derives the collection → chapter → subchapter hierarchy from blob path segments.
/// </summary>
internal sealed class BlobDocumentCatalog : IDocumentCatalog
{
    private const string ContainerName = "documents";
    private readonly BlobServiceClient _blobServiceClient;

    public BlobDocumentCatalog(BlobServiceClient blobServiceClient)
    {
        _blobServiceClient = blobServiceClient;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<Collection>> GetCollectionsAsync(CancellationToken ct = default)
    {
        var container = _blobServiceClient.GetBlobContainerClient(ContainerName);

        // Guard: container may not exist yet if seeder hasn't run
        if (!await container.ExistsAsync(ct))
            return Array.Empty<Collection>();

        var collectionMap = new SortedDictionary<string, CollectionBuilder>(StringComparer.OrdinalIgnoreCase);

        await foreach (var blob in container.GetBlobsAsync(cancellationToken: ct))
        {
            var parts = blob.Name.Split('/');
            // Need at least "Collection/file.pdf" (2 segments)
            if (parts.Length < 2) continue;

            var collectionName = parts[0];
            var fileName = parts[^1];
            var docName = Path.GetFileNameWithoutExtension(fileName);
            var blobPath = blob.Name;
            var id = BlobPathToId(blobPath);
            var sizeBytes = blob.Properties.ContentLength ?? 0L;

            var doc = new DocumentItem(id, docName, blobPath, sizeBytes);

            if (!collectionMap.TryGetValue(collectionName, out var cb))
            {
                cb = new CollectionBuilder(collectionName);
                collectionMap[collectionName] = cb;
            }

            switch (parts.Length)
            {
                case 2:
                    // Collection/file.pdf — direct collection document
                    cb.Documents.Add(doc);
                    break;
                case 3:
                    // Collection/Chapter/file.pdf — chapter document (no subchapter)
                    cb.GetOrAddChapter(parts[1]).Documents.Add(doc);
                    break;
                case 4:
                    // Collection/Chapter/Subchapter/file.pdf — subchapter document
                    cb.GetOrAddChapter(parts[1]).GetOrAddSubchapter(parts[2]).Documents.Add(doc);
                    break;
                // Deeper nesting is not specified; ignore extra segments
            }
        }

        return collectionMap.Values
            .Select(c => c.Build())
            .ToArray();
    }

    /// <inheritdoc/>
    public async Task<(Stream Content, string ContentType, string FileName)?> GetDocumentContentAsync(
        string id, CancellationToken ct = default)
    {
        var blobPath = IdToBlobPath(id);
        if (blobPath is null)
            return null;

        var container = _blobServiceClient.GetBlobContainerClient(ContainerName);
        var blob = container.GetBlobClient(blobPath);

        if (!await blob.ExistsAsync(ct))
            return null;

        var download = await blob.DownloadStreamingAsync(cancellationToken: ct);
        var fileName = Path.GetFileName(blobPath);
        return (download.Value.Content, "application/pdf", fileName);
    }

    // ── ID encoding helpers ────────────────────────────────────────────────

    /// <summary>Converts a blob path to a URL-safe base64url ID (no padding).</summary>
    internal static string BlobPathToId(string blobPath)
    {
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(blobPath))
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');
    }

    /// <summary>Decodes a base64url ID back to its blob path.</summary>
    internal static string? IdToBlobPath(string id)
    {
        try
        {
            var padded = id.Replace('-', '+').Replace('_', '/');
            padded = (padded.Length % 4) switch
            {
                2 => padded + "==",
                3 => padded + "=",
                _ => padded,
            };

            var blobPath = Encoding.UTF8.GetString(Convert.FromBase64String(padded));
            return IsSafeBlobPath(blobPath) ? blobPath : null;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsSafeBlobPath(string? blobPath)
    {
        if (string.IsNullOrWhiteSpace(blobPath) ||
            blobPath.Contains("..", StringComparison.Ordinal) ||
            blobPath.StartsWith('/') ||
            blobPath.StartsWith('\\'))
        {
            return false;
        }

        for (var i = 0; i < blobPath.Length; i++)
        {
            var c = blobPath[i];
            if (c is '\\' or '\0' || char.IsControl(c))
            {
                return false;
            }

            if (c == ':' && i > 0 && IsAsciiLetter(blobPath[i - 1]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAsciiLetter(char c)
    {
        return c is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
    }

    // ── Mutable builder types (used only during list aggregation) ──────────

    private sealed class CollectionBuilder(string name)
    {
        public List<DocumentItem> Documents { get; } = [];
        private SortedDictionary<string, ChapterBuilder> Chapters { get; } = new(StringComparer.OrdinalIgnoreCase);

        public ChapterBuilder GetOrAddChapter(string chapterName)
        {
            if (!Chapters.TryGetValue(chapterName, out var ch))
                Chapters[chapterName] = ch = new ChapterBuilder(chapterName);
            return ch;
        }

        public Collection Build() => new(
            name,
            Chapters.Values.Select(c => c.Build()).ToArray(),
            [.. Documents.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)]);
    }

    private sealed class ChapterBuilder(string name)
    {
        public List<DocumentItem> Documents { get; } = [];
        private SortedDictionary<string, SubchapterBuilder> Subchapters { get; } = new(StringComparer.OrdinalIgnoreCase);

        public SubchapterBuilder GetOrAddSubchapter(string subchapterName)
        {
            if (!Subchapters.TryGetValue(subchapterName, out var sb))
                Subchapters[subchapterName] = sb = new SubchapterBuilder(subchapterName);
            return sb;
        }

        public Chapter Build() => new(
            name,
            Subchapters.Values.Select(s => s.Build()).ToArray(),
            [.. Documents.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)]);
    }

    private sealed class SubchapterBuilder(string name)
    {
        public List<DocumentItem> Documents { get; } = [];

        public Subchapter Build() => new(
            name,
            [.. Documents.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)]);
    }
}

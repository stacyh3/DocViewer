namespace DocViewer.Domain;

/// <summary>
/// Service contract that Tank implements against Azure Blob Storage / Azurite.
/// Mouse calls this indirectly via the HTTP API; Api registers it in DI.
/// </summary>
public interface IDocumentCatalog
{
    /// <summary>Returns the full hierarchy of collections → chapters → subchapters → documents.</summary>
    Task<IReadOnlyList<Collection>> GetCollectionsAsync(CancellationToken ct = default);

    /// <summary>
    /// Streams the PDF content for a given document ID.
    /// Returns null when the ID is unknown or the blob is missing.
    /// </summary>
    Task<(Stream Content, string ContentType, string FileName)?> GetDocumentContentAsync(
        string id, CancellationToken ct = default);
}

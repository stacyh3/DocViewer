using DocViewer.Domain;

namespace DocViewer.Api;

/// <summary>
/// Stub implementation of IDocumentCatalog.
/// TODO(Tank): replace this entire class with a real BlobDocumentCatalog backed by Azurite.
/// Wire-up: remove this registration from Program.cs and register BlobDocumentCatalog instead.
/// </summary>
internal sealed class StubDocumentCatalog : IDocumentCatalog
{
    public Task<IReadOnlyList<Collection>> GetCollectionsAsync(CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<Collection>>(Array.Empty<Collection>());

    public Task<(Stream Content, string ContentType, string FileName)?> GetDocumentContentAsync(
        string id, CancellationToken ct = default)
        => Task.FromResult<(Stream, string, string)?>(null);
}

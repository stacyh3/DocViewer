using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Azure.Storage.Blobs;
using DocViewer.Api;
using DocViewer.Domain;

namespace DocViewer.Tests.Api;

/// <summary>
/// Starts one Azurite blob container (via the Podman CLI) for the entire "Azurite"
/// test collection, then connects with the well-known Azurite dev credentials.
/// If a container runtime is unavailable, IsAvailable=false and every test in the
/// collection is skipped cleanly rather than failing.
///
/// We drive Podman directly rather than via Testcontainers because Testcontainers'
/// Docker-endpoint auto-detection does not initialise against rootless Podman on
/// this host (TypeInitializationException in TestcontainersSettings).
/// </summary>
public sealed class AzuriteFixture : IAsyncLifetime
{
    // Well-known PUBLIC Azurite emulator account — NOT a real secret.
    private const string AccountName = "devstoreaccount1";
    private const string AccountKey =
        "Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==";
    private const string Image = "mcr.microsoft.com/azure-storage/azurite";

    private readonly string _containerName = $"docviewer-test-azurite-{Guid.NewGuid():N}";
    private bool _started;

    public BlobServiceClient? BlobServiceClient { get; private set; }
    public bool IsAvailable { get; private set; }
    public string SkipReason { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        try
        {
            if (!await RunAsync("podman", "--version"))
            {
                Skip("Podman CLI not found on PATH.");
                return;
            }

            var port = GetFreeTcpPort();

            var started = await RunAsync("podman",
                $"run -d --name {_containerName} -p {port}:10000 {Image} " +
                $"azurite-blob --blobHost 0.0.0.0 --skipApiVersionCheck");
            if (!started)
            {
                Skip("Failed to start the Azurite container via Podman.");
                return;
            }
            _started = true;

            var connectionString =
                $"DefaultEndpointsProtocol=http;AccountName={AccountName};AccountKey={AccountKey};" +
                $"BlobEndpoint=http://127.0.0.1:{port}/{AccountName};";

            // Azure.Storage.Blobs 12.29.0 defaults to a newer API version than Azurite
            // can verify against an explicit endpoint; pin to V2024_08_04 to avoid 403s.
            var options = new BlobClientOptions(BlobClientOptions.ServiceVersion.V2024_08_04);
            var client = new BlobServiceClient(connectionString, options);

            await WaitUntilReadyAsync(client);

            BlobServiceClient = client;
            IsAvailable = true;
        }
        catch (Exception ex)
        {
            Skip($"{ex.GetType().Name}: {ex.Message}");
        }
    }

    public async Task DisposeAsync()
    {
        if (_started)
            await RunAsync("podman", $"rm -f {_containerName}");
    }

    private void Skip(string reason)
    {
        IsAvailable = false;
        SkipReason = $"Azurite integration tests skipped — {reason}";
    }

    private static async Task WaitUntilReadyAsync(BlobServiceClient client)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        Exception? last = null;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                await client.GetBlobContainerClient("documents").CreateIfNotExistsAsync();
                return;
            }
            catch (Exception ex)
            {
                last = ex;
                await Task.Delay(500);
            }
        }
        throw new TimeoutException($"Azurite did not become ready within 30s. Last error: {last?.Message}");
    }

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<bool> RunAsync(string file, string args)
    {
        try
        {
            var psi = new ProcessStartInfo(file, args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var proc = Process.Start(psi);
            if (proc is null) return false;
            await proc.WaitForExitAsync();
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}

[CollectionDefinition("Azurite")]
public class AzuriteCollection : ICollectionFixture<AzuriteFixture> { }

/// <summary>
/// Integration tests for BlobDocumentCatalog against a real Azurite instance.
/// Each test calls SetupAsync() which resets the "documents" container to empty,
/// then uploads only the blobs relevant to that scenario.
/// Tests are skipped when the container runtime is unavailable.
/// </summary>
[Collection("Azurite")]
public class DocumentCatalogTests(AzuriteFixture fixture)
{
    private const string ContainerName = "documents";

    private static readonly byte[] MinimalPdfBytes =
        System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj<</Type/Catalog>>endobj\nxref\n0 0\ntrailer<</Root 1 0 R>>\nstartxref\n9\n%%EOF\n");

    // ── Setup helper ───────────────────────────────────────────────────────

    /// <summary>
    /// Clears the documents container (creating it if needed) and returns a
    /// fresh BlobDocumentCatalog wired to the same BlobServiceClient.
    /// </summary>
    private async Task<(BlobDocumentCatalog Catalog, BlobContainerClient Container)> SetupAsync()
    {
        var container = fixture.BlobServiceClient!.GetBlobContainerClient(ContainerName);
        await container.CreateIfNotExistsAsync();

        // Delete all existing blobs so each test starts clean.
        await foreach (var blob in container.GetBlobsAsync())
            await container.GetBlobClient(blob.Name).DeleteIfExistsAsync();

        return (new BlobDocumentCatalog(fixture.BlobServiceClient!), container);
    }

    private static async Task UploadAsync(BlobContainerClient container, string blobPath, byte[]? content = null)
    {
        content ??= MinimalPdfBytes;
        using var ms = new MemoryStream(content);
        await container.GetBlobClient(blobPath).UploadAsync(ms, overwrite: true);
    }

    // ── Tests ──────────────────────────────────────────────────────────────

    [SkippableFact]
    public async Task GetCollectionsAsync_ContainerExists_EmptyBlobs_ReturnsEmptyList()
    {
        Skip.If(!fixture.IsAvailable, fixture.SkipReason);

        var (catalog, _) = await SetupAsync();
        // Container created but no blobs uploaded.
        var result = await catalog.GetCollectionsAsync();

        Assert.Empty(result);
    }

    [SkippableFact]
    public async Task GetCollectionsAsync_TwoSegmentPaths_CollectionWithDirectDocsAndZeroChapters()
    {
        Skip.If(!fixture.IsAvailable, fixture.SkipReason);

        var (catalog, container) = await SetupAsync();
        await UploadAsync(container, "Quick References/emergency-contacts.pdf");
        await UploadAsync(container, "Quick References/facility-map.pdf");
        await UploadAsync(container, "Quick References/hazard-symbols.pdf");

        var result = await catalog.GetCollectionsAsync();

        Assert.Single(result);
        var col = result[0];
        Assert.Equal("Quick References", col.Name);
        Assert.Empty(col.Chapters);
        Assert.Equal(3, col.Documents.Count);
    }

    [SkippableFact]
    public async Task GetCollectionsAsync_ThreeSegmentPaths_ChapterWithDocsAndZeroSubchapters()
    {
        Skip.If(!fixture.IsAvailable, fixture.SkipReason);

        var (catalog, container) = await SetupAsync();
        await UploadAsync(container, "Field Guides/Birds/waterfowl-identification.pdf");
        await UploadAsync(container, "Field Guides/Birds/raptors-of-north-america.pdf");
        await UploadAsync(container, "Field Guides/Mammals/large-ungulates.pdf");

        var result = await catalog.GetCollectionsAsync();

        Assert.Single(result);
        var col = result[0];
        Assert.Equal("Field Guides", col.Name);
        Assert.Empty(col.Documents);
        Assert.Equal(2, col.Chapters.Count);

        var birds = col.Chapters.Single(c => c.Name == "Birds");
        Assert.Equal(2, birds.Documents.Count);
        Assert.Empty(birds.Subchapters);   // 3-segment paths → no subchapters

        var mammals = col.Chapters.Single(c => c.Name == "Mammals");
        Assert.Single(mammals.Documents);
        Assert.Empty(mammals.Subchapters);
    }

    [SkippableFact]
    public async Task GetCollectionsAsync_FourSegmentPaths_FullThreeLevelHierarchy()
    {
        Skip.If(!fixture.IsAvailable, fixture.SkipReason);

        var (catalog, container) = await SetupAsync();
        await UploadAsync(container, "Engineering Handbook/Safety/PPE/ppe-selection-guide.pdf");
        await UploadAsync(container, "Engineering Handbook/Safety/PPE/respiratory-protection.pdf");
        await UploadAsync(container, "Engineering Handbook/Safety/Lockout-Tagout/loto-checklist.pdf");

        var result = await catalog.GetCollectionsAsync();

        Assert.Single(result);
        var col = result[0];
        Assert.Equal("Engineering Handbook", col.Name);
        Assert.Empty(col.Documents);
        Assert.Single(col.Chapters);

        var safety = col.Chapters[0];
        Assert.Equal("Safety", safety.Name);
        Assert.Empty(safety.Documents);    // 4-segment paths → docs are in subchapters
        Assert.Equal(2, safety.Subchapters.Count);

        var ppe = safety.Subchapters.Single(s => s.Name == "PPE");
        Assert.Equal(2, ppe.Documents.Count);

        var loto = safety.Subchapters.Single(s => s.Name == "Lockout-Tagout");
        Assert.Single(loto.Documents);
    }

    [SkippableFact]
    public async Task GetCollectionsAsync_AllShapes_FourCollectionsWithCorrectStructure()
    {
        Skip.If(!fixture.IsAvailable, fixture.SkipReason);

        var (catalog, container) = await SetupAsync();

        // 2-segment: collection doc (no chapters)
        await UploadAsync(container, "Quick References/emergency-contacts.pdf");

        // 3-segment: chapter doc (no subchapters)
        await UploadAsync(container, "Field Guides/Birds/waterfowl-identification.pdf");

        // 4-segment: subchapter doc (full 3 levels)
        await UploadAsync(container, "Engineering Handbook/Safety/PPE/ppe-selection-guide.pdf");

        // Mixed: direct doc + chapter doc (no subchapters)
        await UploadAsync(container, "Legal & Compliance/gdpr-overview.pdf");
        await UploadAsync(container, "Legal & Compliance/Privacy/data-retention-policy.pdf");
        await UploadAsync(container, "Legal & Compliance/Privacy/cookie-policy.pdf");

        var result = await catalog.GetCollectionsAsync();

        Assert.Equal(4, result.Count);

        // Quick References: direct docs only
        var qr = result.Single(c => c.Name == "Quick References");
        Assert.Single(qr.Documents);
        Assert.Empty(qr.Chapters);

        // Field Guides: chapters only, zero subchapters
        var fg = result.Single(c => c.Name == "Field Guides");
        Assert.Empty(fg.Documents);
        Assert.Single(fg.Chapters);
        Assert.Empty(fg.Chapters[0].Subchapters);

        // Engineering Handbook: full 3-level
        var eh = result.Single(c => c.Name == "Engineering Handbook");
        Assert.Empty(eh.Documents);
        Assert.Single(eh.Chapters);
        Assert.Single(eh.Chapters[0].Subchapters);
        Assert.Equal("PPE", eh.Chapters[0].Subchapters[0].Name);

        // Legal & Compliance: mixed — direct doc AND chapter with docs, no subchapters
        var legal = result.Single(c => c.Name == "Legal & Compliance");
        Assert.Single(legal.Documents);
        Assert.Equal("gdpr-overview", legal.Documents[0].Name);
        Assert.Single(legal.Chapters);
        Assert.Equal("Privacy", legal.Chapters[0].Name);
        Assert.Empty(legal.Chapters[0].Subchapters);
        Assert.Equal(2, legal.Chapters[0].Documents.Count);
    }

    [SkippableFact]
    public async Task DocumentId_Base64UrlRoundtrip_DecodesBackToBlobPath()
    {
        Skip.If(!fixture.IsAvailable, fixture.SkipReason);

        var (catalog, container) = await SetupAsync();
        const string blobPath = "Engineering Handbook/Safety/PPE/ppe-selection-guide.pdf";
        await UploadAsync(container, blobPath);

        var result = await catalog.GetCollectionsAsync();
        var doc = result.Single().Chapters.Single().Subchapters.Single().Documents.Single();

        // The document ID must round-trip back to the exact blob path.
        var decodedPath = BlobDocumentCatalog.IdToBlobPath(doc.Id);
        Assert.Equal(blobPath, decodedPath);

        // The blob path stored on the document must also match.
        Assert.Equal(blobPath, doc.BlobPath);
    }

    [SkippableFact]
    public async Task DocumentId_BlobPathToId_ProducesUrlSafeBase64()
    {
        Skip.If(!fixture.IsAvailable, fixture.SkipReason);

        // Independently verify the static encoding helper.
        var id = BlobDocumentCatalog.BlobPathToId("Engineering Handbook/Safety/PPE/ppe-selection-guide.pdf");

        // URL-safe base64: must not contain '+', '/', or padding '='
        Assert.DoesNotContain("+", id);
        Assert.DoesNotContain("/", id);
        Assert.DoesNotContain("=", id);
    }

    [SkippableFact]
    public async Task GetDocumentContentAsync_ExistingBlob_ReturnsPdfHeaderAndCorrectContentType()
    {
        Skip.If(!fixture.IsAvailable, fixture.SkipReason);

        var (catalog, container) = await SetupAsync();
        const string blobPath = "Quick References/emergency-contacts.pdf";
        await UploadAsync(container, blobPath, MinimalPdfBytes);

        var id = BlobDocumentCatalog.BlobPathToId(blobPath);
        var result = await catalog.GetDocumentContentAsync(id);

        Assert.NotNull(result);
        Assert.Equal("application/pdf", result!.Value.ContentType);
        Assert.Equal("emergency-contacts.pdf", result.Value.FileName);

        // First four bytes must be %PDF.
        var header = new byte[4];
        await result.Value.Content.ReadExactlyAsync(header);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(header));

        await result.Value.Content.DisposeAsync();
    }

    [SkippableFact]
    public async Task GetDocumentContentAsync_UnknownId_ReturnsNull()
    {
        Skip.If(!fixture.IsAvailable, fixture.SkipReason);

        var (catalog, _) = await SetupAsync();
        var id = BlobDocumentCatalog.BlobPathToId("NonExistent/Collection/ghost.pdf");
        var result = await catalog.GetDocumentContentAsync(id);

        Assert.Null(result);
    }

    [SkippableFact]
    public async Task GetDocumentContentAsync_MalformedId_ReturnsNull()
    {
        Skip.If(!fixture.IsAvailable, fixture.SkipReason);

        var (catalog, _) = await SetupAsync();
        // Not a valid base64url string — should be caught and return null, not throw.
        var result = await catalog.GetDocumentContentAsync("!!!not_valid_base64!!!");

        Assert.Null(result);
    }

    [SkippableFact]
    public async Task GetCollectionsAsync_ContainerDoesNotExist_ReturnsEmptyList()
    {
        Skip.If(!fixture.IsAvailable, fixture.SkipReason);

        // Delete the container entirely — BlobDocumentCatalog should return [] gracefully.
        var container = fixture.BlobServiceClient!.GetBlobContainerClient(ContainerName);
        await container.DeleteIfExistsAsync();

        var catalog = new BlobDocumentCatalog(fixture.BlobServiceClient!);
        var result = await catalog.GetCollectionsAsync();

        Assert.Empty(result);
    }

    [SkippableFact]
    public async Task GetCollectionsAsync_MultipleCollections_SortedAlphabetically()
    {
        Skip.If(!fixture.IsAvailable, fixture.SkipReason);

        var (catalog, container) = await SetupAsync();
        await UploadAsync(container, "Zebra Collection/doc.pdf");
        await UploadAsync(container, "Alpha Collection/doc.pdf");
        await UploadAsync(container, "Middle Collection/doc.pdf");

        var result = await catalog.GetCollectionsAsync();

        Assert.Equal(3, result.Count);
        Assert.Equal("Alpha Collection", result[0].Name);
        Assert.Equal("Middle Collection", result[1].Name);
        Assert.Equal("Zebra Collection", result[2].Name);
    }
}

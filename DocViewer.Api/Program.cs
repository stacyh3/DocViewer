using DocViewer.Api;
using DocViewer.Domain;

var builder = WebApplication.CreateBuilder(args);

// Aspire service defaults: OpenTelemetry, health checks, service discovery.
builder.AddServiceDefaults();

// Wire BlobServiceClient from the Aspire-injected "blobs" connection string.
// When running under Aspire, the value comes from the Azurite emulator reference.
// For standalone runs, set ConnectionStrings__blobs to the Azurite dev connection string.
builder.AddAzureBlobServiceClient("blobs");

builder.Services.AddSingleton<IDocumentCatalog, BlobDocumentCatalog>();

// Seed sample PDFs into Azurite on startup (idempotent — skips existing blobs).
builder.Services.AddHostedService<SampleDataSeeder>();

builder.Services.AddOpenApi();

var app = builder.Build();

// ── Serve Blazor WASM static files ────────────────────────────────────────
// The Client project is referenced; its static web assets (including the WASM
// runtime under /_framework) are merged into this host's static web asset
// manifest. MapStaticAssets() serves all of them — both the fingerprinted
// framework files and the fingerprinted logical routes that Blazor's runtime
// import map resolves to (e.g. js/offline.js -> js/offline.<hash>.js).
//
// NOTE: Do NOT also call UseBlazorFrameworkFiles(). It registers its own
// /_framework/* middleware that collides with the MapStaticAssets() endpoints,
// causing every framework file to 500 ("request reached the end of the
// pipeline without executing the endpoint"). MapStaticAssets() alone is the
// correct .NET 9+ way to serve a referenced WASM client's assets.
app.MapStaticAssets();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

// ── API endpoints ──────────────────────────────────────────────────────────

// GET /api/collections
// Returns the full collection → chapter → subchapter → document hierarchy.
app.MapGet("/api/collections", async (IDocumentCatalog catalog, CancellationToken ct) =>
{
    var collections = await catalog.GetCollectionsAsync(ct);
    return Results.Ok(collections);
})
.WithName("GetCollections")
.WithOpenApi();

// GET /api/documents/{id}/content
// Streams the PDF. `id` is the base64url encoding of the blob path.
// Returns 404 when the document is not found.
app.MapGet("/api/documents/{id}/content", async (string id, IDocumentCatalog catalog, CancellationToken ct) =>
{
    var result = await catalog.GetDocumentContentAsync(id, ct);
    if (result is null)
        return Results.NotFound();

    var (stream, contentType, fileName) = result.Value;
    return Results.File(stream, contentType, fileName);
})
.WithName("GetDocumentContent")
.WithOpenApi();

// ── Fallback: serve Blazor WASM for all non-API routes ────────────────────
app.MapFallbackToFile("index.html");

app.Run();

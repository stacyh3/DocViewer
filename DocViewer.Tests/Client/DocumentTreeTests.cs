using Bunit;
using DocViewer.Client.Layout;
using DocViewer.Client.Services;
using DocViewer.Domain;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using System.Net;
using System.Text;
using System.Text.Json;

namespace DocViewer.Tests.Client;

/// <summary>
/// bUnit component tests for NavMenu.
/// Verifies that given a fixed Collection[], the MudBlazor tree renders all
/// names (including the optional-level shapes: collection-direct-docs, chapter-only,
/// full 3-level, mixed), and that offline/empty states render correctly.
///
/// Each test uses an `await using` BunitContext so the DI container is disposed
/// asynchronously — required because OfflineJsInterop only implements
/// IAsyncDisposable and would throw under bUnit's synchronous Dispose path.
/// </summary>
public class DocumentTreeTests
{
    // ── Fixed test data covering every optional-level shape ────────────────

    // Shape A: collection with direct docs only — no chapters, no subchapters
    private static readonly Collection QuickReferences = new(
        "Quick References",
        Chapters: [],
        Documents: [
            new DocumentItem("id1", "Emergency Contacts", "Quick References/emergency-contacts.pdf", 100),
            new DocumentItem("id2", "Facility Map", "Quick References/facility-map.pdf", 200),
        ]);

    // Shape B: collection with chapters only — no subchapters under any chapter
    private static readonly Collection FieldGuides = new(
        "Field Guides",
        Chapters: [
            new Chapter("Birds",
                Subchapters: [],
                Documents: [
                    new DocumentItem("id3", "Waterfowl Identification", "Field Guides/Birds/waterfowl-identification.pdf", 300),
                ]),
        ],
        Documents: []);

    // Shape C: mixed — a chapter with direct docs (no subchapters) AND collection-level direct docs
    private static readonly Collection LegalCompliance = new(
        "Legal and Compliance",
        Chapters: [
            new Chapter("Privacy",
                Subchapters: [],
                Documents: [
                    new DocumentItem("id4", "Data Retention Policy", "Legal/Privacy/data-retention-policy.pdf", 400),
                ]),
        ],
        Documents: [
            new DocumentItem("id5", "GDPR Overview", "Legal/gdpr-overview.pdf", 500),
        ]);

    // Shape D: full 3-level — collection → chapter → subchapter → document
    private static readonly Collection EngineeringHandbook = new(
        "Engineering Handbook",
        Chapters: [
            new Chapter("Safety",
                Subchapters: [
                    new Subchapter("PPE", [
                        new DocumentItem("id6", "PPE Selection Guide", "Eng/Safety/PPE/ppe.pdf", 600),
                    ]),
                ],
                Documents: []),
        ],
        Documents: []);

    private static readonly Collection[] AllCollections =
        [QuickReferences, FieldGuides, LegalCompliance, EngineeringHandbook];

    // ── Service setup helper ───────────────────────────────────────────────

    /// <summary>
    /// Registers all services NavMenu needs onto the supplied context.
    /// Returns the OfflineStateService so tests can toggle offline mode before rendering.
    /// </summary>
    private static OfflineStateService SetupServices(BunitContext ctx, Collection[] collections)
    {
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        ctx.Services.AddSingleton<OfflineStateService>();
        ctx.Services.AddSingleton<ViewerStateService>();
        ctx.Services.AddSingleton<OfflineJsInterop>();

        // Fake HTTP handler that returns the test collections JSON for any request.
        var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var json = JsonSerializer.Serialize(collections, jsonOptions);
        ctx.Services.AddSingleton(new HttpClient(new FakeHttpHandler(json))
            { BaseAddress = new Uri("http://localhost/") });

        ctx.Services.AddSingleton<DocumentApiClient>();
        ctx.Services.AddSingleton<SyncService>();

        return ctx.Services.GetRequiredService<OfflineStateService>();
    }

    // ── Tests ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task NavMenu_RendersWithoutThrowingOnInitialization()
    {
        await using var ctx = new BunitContext();
        SetupServices(ctx, AllCollections);
        // Verifies that the component renders (including async loading) without crashing.
        var cut = ctx.Render<NavMenu>();
        Assert.NotNull(cut);
    }

    [Fact]
    public async Task NavMenu_ShowsAllCollectionNames()
    {
        await using var ctx = new BunitContext();
        SetupServices(ctx, AllCollections);
        var cut = ctx.Render<NavMenu>();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Quick References", cut.Markup);
            Assert.Contains("Field Guides", cut.Markup);
            Assert.Contains("Legal and Compliance", cut.Markup);
            Assert.Contains("Engineering Handbook", cut.Markup);
        }, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task NavMenu_ShowsChapterNames()
    {
        await using var ctx = new BunitContext();
        SetupServices(ctx, AllCollections);
        var cut = ctx.Render<NavMenu>();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Birds", cut.Markup);
            Assert.Contains("Privacy", cut.Markup);
            Assert.Contains("Safety", cut.Markup);
        }, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task NavMenu_ShowsSubchapterName_FullThreeLevelShape()
    {
        // Specifically exercises the full 3-level path: Engineering Handbook → Safety → PPE
        await using var ctx = new BunitContext();
        SetupServices(ctx, [EngineeringHandbook]);
        var cut = ctx.Render<NavMenu>();

        cut.WaitForAssertion(() =>
            Assert.Contains("PPE", cut.Markup),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task NavMenu_ShowsDocumentNames()
    {
        await using var ctx = new BunitContext();
        SetupServices(ctx, AllCollections);
        var cut = ctx.Render<NavMenu>();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Emergency Contacts", cut.Markup);
            Assert.Contains("Waterfowl Identification", cut.Markup);
            Assert.Contains("GDPR Overview", cut.Markup);
            Assert.Contains("PPE Selection Guide", cut.Markup);
        }, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task NavMenu_CollectionWithDirectDocsOnly_AllDocNamesVisible()
    {
        // Shape A: Quick References has only collection-level docs, zero chapters.
        // Both document names must appear even though there are no chapter items.
        await using var ctx = new BunitContext();
        SetupServices(ctx, [QuickReferences]);
        var cut = ctx.Render<NavMenu>();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Quick References", cut.Markup);
            Assert.Contains("Emergency Contacts", cut.Markup);
            Assert.Contains("Facility Map", cut.Markup);
        }, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task NavMenu_ChapterWithDirectDocsNoSubchapters_ChapterDocVisible()
    {
        // Shape B/C: chapter has direct docs but no subchapters.
        await using var ctx = new BunitContext();
        SetupServices(ctx, [FieldGuides]);
        var cut = ctx.Render<NavMenu>();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("Birds", cut.Markup);
            Assert.Contains("Waterfowl Identification", cut.Markup);
        }, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task NavMenu_MixedShape_DirectAndChapterDocsVisible()
    {
        // Shape C: Legal and Compliance has both collection-level docs AND a chapter with docs.
        await using var ctx = new BunitContext();
        SetupServices(ctx, [LegalCompliance]);
        var cut = ctx.Render<NavMenu>();

        cut.WaitForAssertion(() =>
        {
            Assert.Contains("GDPR Overview", cut.Markup);        // collection-level doc
            Assert.Contains("Data Retention Policy", cut.Markup); // chapter doc under Privacy
            Assert.Contains("Privacy", cut.Markup);               // chapter name
        }, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task NavMenu_EmptyCollections_Online_ShowsNoDocumentsMessage()
    {
        await using var ctx = new BunitContext();
        SetupServices(ctx, []);
        var cut = ctx.Render<NavMenu>();

        cut.WaitForAssertion(() =>
            Assert.Contains("No document collections found", cut.Markup),
            TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task NavMenu_EmptyCollections_OfflineMode_ShowsOfflineCacheMessage()
    {
        // Toggle offline mode BEFORE rendering — OfflineState.IsOffline is true when
        // the component initialises, so ApiClient uses the JS cache path (returns null/[]).
        await using var ctx = new BunitContext();
        var offlineState = SetupServices(ctx, []);
        offlineState.ToggleOfflineMode();

        var cut = ctx.Render<NavMenu>();

        cut.WaitForAssertion(() =>
            Assert.Contains("No collections cached for offline use", cut.Markup),
            TimeSpan.FromSeconds(5));
    }

    // ── Private helpers ────────────────────────────────────────────────────

    private sealed class FakeHttpHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            return Task.FromResult(response);
        }
    }
}

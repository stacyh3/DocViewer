using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace DocViewer.Api;

/// <summary>
/// Hosted service that seeds sample PDF documents into Azurite on startup.
/// Idempotent: blobs that already exist are skipped, so restarts are safe.
/// </summary>
internal sealed class SampleDataSeeder : IHostedService
{
    private const string ContainerName = "documents";

    // ── Sample library ─────────────────────────────────────────────────────
    // Shape legend:
    //   2-segment paths → direct collection documents  (no chapters)
    //   3-segment paths → chapter documents            (no subchapters)
    //   4-segment paths → subchapter documents         (full 3 levels)

    private static readonly (string BlobPath, string Title)[] SampleBlobs =
    [
        // 1. Engineering Handbook — full 3 levels: chapters + subchapters
        ("Engineering Handbook/Safety/Lockout-Tagout/energy-control-procedures.pdf",  "Energy Control Procedures"),
        ("Engineering Handbook/Safety/Lockout-Tagout/loto-checklist.pdf",             "LOTO Checklist"),
        ("Engineering Handbook/Safety/PPE/ppe-selection-guide.pdf",                   "PPE Selection Guide"),
        ("Engineering Handbook/Safety/PPE/respiratory-protection.pdf",                "Respiratory Protection"),
        ("Engineering Handbook/Electrical Systems/wiring-standards.pdf",              "Wiring Standards"),
        ("Engineering Handbook/Electrical Systems/arc-flash-protection.pdf",          "Arc Flash Protection"),

        // 2. Field Guides — chapters only (no subchapters)
        ("Field Guides/Birds/waterfowl-identification.pdf",   "Waterfowl Identification"),
        ("Field Guides/Birds/raptors-of-north-america.pdf",   "Raptors of North America"),
        ("Field Guides/Mammals/large-ungulates.pdf",          "Large Ungulates"),
        ("Field Guides/Mammals/small-mammals-guide.pdf",      "Small Mammals Guide"),

        // 3. Quick References — direct collection docs (no chapters)
        ("Quick References/emergency-contacts.pdf", "Emergency Contacts"),
        ("Quick References/facility-map.pdf",        "Facility Map"),
        ("Quick References/hazard-symbols.pdf",      "Hazard Symbols"),

        // 4. Legal & Compliance — mixed: chapters + direct docs
        ("Legal & Compliance/gdpr-overview.pdf",                   "GDPR Overview"),
        ("Legal & Compliance/Privacy/data-retention-policy.pdf",   "Data Retention Policy"),
        ("Legal & Compliance/Privacy/cookie-policy.pdf",           "Cookie Policy"),

        // 5. Training Materials — chapters + subchapters
        ("Training Materials/Module A/slides-module-a.pdf",                          "Slides Module A"),
        ("Training Materials/Module A/quiz-module-a.pdf",                            "Quiz Module A"),
        ("Training Materials/Module B/Lab Exercises/lab1-safety-basics.pdf",         "Lab 1 Safety Basics"),
        ("Training Materials/Module B/Lab Exercises/lab2-equipment-operations.pdf",  "Lab 2 Equipment Operations"),
    ];

    private readonly BlobServiceClient _blobServiceClient;
    private readonly ILogger<SampleDataSeeder> _logger;

    public SampleDataSeeder(BlobServiceClient blobServiceClient, ILogger<SampleDataSeeder> logger)
    {
        _blobServiceClient = blobServiceClient;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        QuestPDF.Settings.License = LicenseType.Community;

        var container = _blobServiceClient.GetBlobContainerClient(ContainerName);
        await container.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

        int seeded = 0;
        int skipped = 0;

        foreach (var (blobPath, title) in SampleBlobs)
        {
            var blob = container.GetBlobClient(blobPath);

            if (await blob.ExistsAsync(cancellationToken))
            {
                _logger.LogDebug("Skipping existing blob: {BlobPath}", blobPath);
                skipped++;
                continue;
            }

            var pdfBytes = GeneratePdf(blobPath, title);

            using var stream = new MemoryStream(pdfBytes);
            await blob.UploadAsync(stream, new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders { ContentType = "application/pdf" }
            }, cancellationToken);

            _logger.LogInformation("Seeded blob: {BlobPath} ({Bytes} bytes)", blobPath, pdfBytes.Length);
            seeded++;
        }

        _logger.LogInformation(
            "SampleDataSeeder complete — seeded: {Seeded}, skipped (already existed): {Skipped}",
            seeded, skipped);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // ── PDF generation ─────────────────────────────────────────────────────

    private static byte[] GeneratePdf(string blobPath, string title)
    {
        var segments = blobPath.Split('/');
        var collection  = segments[0];
        var chapter     = segments.Length > 2 ? segments[1] : null;
        var subchapter  = segments.Length > 3 ? segments[2] : null;

        return Document.Create(doc =>
        {
            doc.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(2, Unit.Centimetre);
                page.DefaultTextStyle(t => t.FontSize(11));

                page.Header()
                    .PaddingBottom(12)
                    .Column(header =>
                    {
                        header.Item()
                            .Text(title)
                            .Bold()
                            .FontSize(22)
                            .FontColor(Colors.Blue.Darken2);

                        header.Item()
                            .Text(collection)
                            .FontSize(13)
                            .FontColor(Colors.Grey.Darken2);
                    });

                page.Content()
                    .Column(col =>
                    {
                        // Breadcrumb
                        col.Item().PaddingBottom(16).Text(text =>
                        {
                            text.Span("Location: ").SemiBold();
                            text.Span(collection);
                            if (chapter is not null)    { text.Span(" › ").FontColor(Colors.Grey.Medium); text.Span(chapter); }
                            if (subchapter is not null) { text.Span(" › ").FontColor(Colors.Grey.Medium); text.Span(subchapter); }
                            text.Span(" › ").FontColor(Colors.Grey.Medium);
                            text.Span(title);
                        });

                        // Horizontal rule
                        col.Item().PaddingBottom(16)
                            .LineHorizontal(1)
                            .LineColor(Colors.Grey.Lighten1);

                        // Summary section
                        col.Item().PaddingBottom(8)
                            .Text("Document Summary")
                            .SemiBold()
                            .FontSize(15);

                        col.Item().PaddingBottom(16).Text(
                            $"This document — \"{title}\" — is part of the {collection} collection" +
                            (chapter is not null ? $", chapter \"{chapter}\"" : "") +
                            (subchapter is not null ? $", subchapter \"{subchapter}\"" : "") +
                            ". It has been generated by the DocViewer sample data seeder to " +
                            "demonstrate hierarchical document browsing with real, viewable PDFs.");

                        // Details table
                        col.Item().PaddingBottom(8)
                            .Text("Details")
                            .SemiBold()
                            .FontSize(15);

                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                cols.ConstantColumn(120);
                                cols.RelativeColumn();
                            });

                            AddRow(table, "Collection",  collection);
                            if (chapter    is not null) AddRow(table, "Chapter",    chapter);
                            if (subchapter is not null) AddRow(table, "Subchapter", subchapter);
                            AddRow(table, "Document",    title);
                            AddRow(table, "Blob Path",   blobPath);
                            AddRow(table, "Format",      "PDF / application/pdf");
                        });

                        // Filler content to produce meaningful page length
                        col.Item().PaddingTop(24).PaddingBottom(8)
                            .Text("Content Overview")
                            .SemiBold()
                            .FontSize(15);

                        col.Item().Text(
                            BuildOverviewParagraph(title, collection, chapter, subchapter));

                        col.Item().PaddingTop(16)
                            .Text("Usage Notes")
                            .SemiBold()
                            .FontSize(15);

                        col.Item().PaddingTop(8).Text(
                            "This document is available through the DocViewer PWA. " +
                            "When viewed online, the PDF is streamed directly from Azure Blob Storage. " +
                            "When offline, a previously cached copy is served from the browser's Cache API. " +
                            "Use the online/offline toggle in the application header to switch modes. " +
                            "The document hierarchy (Collection › Chapter › Subchapter) is reflected " +
                            "in the navigation tree on the left-hand side of the viewer.");

                        col.Item().PaddingTop(16).Text(
                            "For questions about the content or the document management system, " +
                            "contact your system administrator. This seeded content is for " +
                            "demonstration purposes and should be replaced with real documents " +
                            "before going to production.");
                    });

                page.Footer()
                    .AlignCenter()
                    .Text(text =>
                    {
                        text.Span("Page ").FontColor(Colors.Grey.Medium);
                        text.CurrentPageNumber().FontColor(Colors.Grey.Medium);
                        text.Span(" of ").FontColor(Colors.Grey.Medium);
                        text.TotalPages().FontColor(Colors.Grey.Medium);
                        text.Span($"   |   {title}").FontColor(Colors.Grey.Lighten1);
                    });
            });
        }).GeneratePdf();
    }

    private static void AddRow(TableDescriptor table, string label, string value)
    {
        table.Cell().Background(Colors.Grey.Lighten4).Padding(6)
            .Text(label).SemiBold().FontSize(10);
        table.Cell().Padding(6)
            .Text(value).FontSize(10);
    }

    private static string BuildOverviewParagraph(
        string title, string collection, string? chapter, string? subchapter)
    {
        return $"The \"{title}\" document provides detailed guidance relevant to its area within the " +
               $"{collection} library. " +
               (chapter is not null
                   ? $"As part of the \"{chapter}\" chapter, it addresses topics specifically " +
                     $"scoped to that domain. "
                   : "It is a top-level reference document accessible directly under the collection root. ") +
               (subchapter is not null
                   ? $"Within the \"{subchapter}\" subchapter, the material is further focused on " +
                     $"a narrower set of procedures and reference information. "
                   : "") +
               "Readers should refer to adjacent documents in the same chapter or subchapter for " +
               "complementary information. Cross-references to related collections may also be found " +
               "in the table of contents maintained by the document management team. " +
               "All documents are version-controlled and subject to periodic review cycles.";
    }
}

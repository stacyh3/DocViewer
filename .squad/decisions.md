# Decisions

## ADR: DocViewer Architecture

**Date:** 2026-06-17  
**Author:** Trinity (Lead / Architect)  
**Status:** Accepted

---

### Context

We need a Progressive Web App that browses PDF documents stored in Azure Blob Storage (Azurite emulator), displays them inline, supports offline caching, and exposes an online/offline toggle. The team builds in parallel (Mouse → UI, Tank → storage, Apoc → tests), so all contracts must be locked before anyone starts.

---

### Decision

#### Hosting model: Blazor WebAssembly (standalone PWA) — NOT Blazor Server

PWA offline caching and the online/offline toggle require the app to run inside the browser. Blazor Server would require a live SignalR connection and cannot function offline. Blazor WASM ships as static files, supports Service Workers natively, and runs fully client-side after first load. This is the only viable choice.

#### Project structure

```
DocViewer.sln(x)
├── DocViewer.AppHost          — Aspire orchestrator (runs Azurite + Api)
├── DocViewer.ServiceDefaults  — Aspire shared OpenTelemetry / health-check defaults
├── DocViewer.Domain           — Shared C# records + IDocumentCatalog interface
├── DocViewer.Api              — ASP.NET Core Web API (hosts WASM static files + minimal API)
├── DocViewer.Client           — Blazor WebAssembly PWA (MudBlazor UI)
└── DocViewer.Tests            — xUnit + bUnit test project
```

#### Aspire orchestration (DocViewer.AppHost)

```csharp
var storage = builder.AddAzureStorage("storage").RunAsEmulator(); // Azurite via Podman
var blobs   = storage.AddBlobs("blobs");
builder.AddProject<Projects.DocViewer_Api>("docviewer-api")
       .WithReference(blobs)
       .WaitFor(blobs);
```

Aspire injects the Azurite connection string into `DocViewer.Api` via environment variable `ConnectionStrings__blobs`. Tank's `BlobServiceClient` reads it via `builder.Configuration.GetConnectionString("blobs")` or via `AddAzureBlobServiceClient("blobs")` (Aspire component package).

The Azurite dev connection string (`UseDevelopmentStorage=true`) is a well-known public emulator credential — safe to commit to source control.

#### Hosted Blazor WASM (manual wiring — hosted template removed in .NET 8+)

`DocViewer.Api` references `DocViewer.Client` as a project. At runtime:

```csharp
app.UseBlazorFrameworkFiles();   // serves /_framework/* from Client build output
app.UseStaticFiles();            // serves wwwroot assets
app.MapFallbackToFile("index.html"); // SPA fallback
```

The WASM app's `HttpClient.BaseAddress` is the Api's own base URL, so all `/api/*` calls resolve correctly without CORS configuration.

---

### API Contract

#### `GET /api/collections`

Returns the full document hierarchy as JSON.

**Response:** `200 OK` — `application/json` — `Collection[]`

```json
[
  {
    "name": "Engineering Standards",
    "chapters": [
      {
        "name": "Safety",
        "subchapters": [
          {
            "name": "Fire Prevention",
            "documents": [
              {
                "id": "RW5naW5lZXJpbmcgU3RhbmRhcmRzL1NhZmV0eS9GaXJlIFByZXZlbnRpb24vaW50cm8ucGRm",
                "name": "Intro",
                "blobPath": "Engineering Standards/Safety/Fire Prevention/intro.pdf",
                "sizeBytes": 45231
              }
            ]
          }
        ],
        "documents": []
      }
    ],
    "documents": []
  }
]
```

#### `GET /api/documents/{id}/content`

Streams the PDF bytes for a given document.

**Path parameter:** `id` — base64url encoding of `blobPath` (URL-safe, no padding issues).  
**Response:** `200 OK` — `application/pdf` — binary stream with `Content-Disposition: inline; filename="<name>.pdf"`  
**Error:** `404 Not Found` — when `id` is unknown or blob is missing.

##### ID encoding

```csharp
// Encode:  id = Base64UrlEncode(Encoding.UTF8.GetBytes(blobPath))
// Decode:  blobPath = Encoding.UTF8.GetString(Base64UrlDecode(id))
```

Tank implements `Base64UrlEncode` / `Base64UrlDecode` using `Convert.ToBase64String` with `+→-`, `/→_`, and `=` stripped. The same logic runs in `DocumentItem` factory methods Tank exposes.

---

### Blob Storage Layout

**Container name:** `documents`

**Blob naming convention:** `{Collection}/{Chapter}/{Subchapter}/{FileName}.pdf`

- `Chapter` and `Subchapter` segments are **optional**.
- A blob at `Engineering Standards/intro.pdf` belongs directly to the collection with no chapter.
- A blob at `Engineering Standards/Safety/intro.pdf` belongs to chapter "Safety" with no subchapter.
- A blob at `Engineering Standards/Safety/Fire Prevention/intro.pdf` belongs to subchapter "Fire Prevention" inside chapter "Safety".

Tank's `BlobDocumentCatalog.GetCollectionsAsync` derives the hierarchy by:
1. Listing all blobs in container `documents` with `BlobHierarchyItem` (`/` as delimiter) recursively.
2. Splitting each `BlobItem.Name` by `/` to extract up to 4 segments.
3. Grouping into `Collection → Chapter → Subchapter → DocumentItem`.

#### Sample data layout (Tank seeds on startup)

```
documents/
  Engineering Standards/Safety/Fire Prevention/fire-safety-intro.pdf
  Engineering Standards/Safety/Electrical/electrical-hazards.pdf
  Engineering Standards/Quality/iso9001-overview.pdf
  Operations Manual/Chapter 1/getting-started.pdf
  Operations Manual/Chapter 1/system-requirements.pdf
  Operations Manual/Chapter 2/Maintenance/scheduled-maintenance.pdf
  Operations Manual/quick-reference.pdf
  Legal & Compliance/gdpr-overview.pdf
  Legal & Compliance/Privacy/data-retention-policy.pdf
  Legal & Compliance/Privacy/cookie-policy.pdf
  Training Materials/onboarding-checklist.pdf
  Training Materials/Module A/slides-module-a.pdf
  Training Materials/Module B/Lab Exercises/lab1.pdf
```

---

### Domain Model (DocViewer.Domain)

```csharp
namespace DocViewer.Domain;

public record DocumentItem(string Id, string Name, string BlobPath, long SizeBytes);
public record Subchapter(string Name, IReadOnlyList<DocumentItem> Documents);
public record Chapter(string Name, IReadOnlyList<Subchapter> Subchapters, IReadOnlyList<DocumentItem> Documents);
public record Collection(string Name, IReadOnlyList<Chapter> Chapters, IReadOnlyList<DocumentItem> Documents);

public interface IDocumentCatalog {
    Task<IReadOnlyList<Collection>> GetCollectionsAsync(CancellationToken ct = default);
    Task<(Stream Content, string ContentType, string FileName)?> GetDocumentContentAsync(string id, CancellationToken ct = default);
}
```

---

### What Each Agent Owns Next

#### Tank (backend / storage)

- **File:** `DocViewer.Api/BlobDocumentCatalog.cs` — implement `IDocumentCatalog` against `BlobServiceClient`.
  - Add `Aspire.Azure.Storage.Blobs` package to `DocViewer.Api`.
  - Register via `builder.AddAzureBlobServiceClient("blobs")` + `builder.Services.AddSingleton<IDocumentCatalog, BlobDocumentCatalog>()`.
  - Replace `StubDocumentCatalog` registration in `Program.cs`.
- **File:** `DocViewer.Api/SampleDataSeeder.cs` — `IHostedService` that creates the `documents` container and uploads sample PDFs from embedded resources on startup.
- Sample PDFs: create or embed minimal valid single-page PDFs for each path listed above.

#### Mouse (frontend / UI)

- **File:** `DocViewer.Client/Services/DocumentApiClient.cs` — typed `HttpClient` wrapper calling `/api/collections` and `/api/documents/{id}/content`.
- **File:** `DocViewer.Client/Layout/NavMenu.razor` — replace TODO stub with `MudTreeView<CollectionTreeNode>` showing the full hierarchy. Lazy-load from Api on startup.
- **File:** `DocViewer.Client/Pages/Home.razor` — replace TODO stub with PDF viewer (embed `<iframe>` or `<object>` backed by a Blob URL created from the streamed bytes).
- **Feature:** Online/offline toggle button in `MainLayout.razor` AppBar. When offline, all HTTP calls use cached IndexedDB/Cache API data.
- **Feature:** Service Worker (`service-worker.published.js`) caching strategy — cache `/api/collections` response and PDF blobs in Cache API on first fetch; serve from cache when offline.

#### Apoc (tests)

- **File:** `DocViewer.Tests/Domain/ModelTests.cs` — unit tests for `Collection`, `Chapter`, `Subchapter`, `DocumentItem` record equality and construction.
- **File:** `DocViewer.Tests/Api/DocumentCatalogTests.cs` — integration tests for `IDocumentCatalog` against a real Azurite container (use `Aspire.Hosting.Testing` or `Testcontainers.Azurite`).
- **File:** `DocViewer.Tests/Client/NavMenuTests.cs` — bUnit component test for the NavMenu tree rendering given a known `Collection[]`.

---

### Rationale for Key Choices

| Choice | Reason |
|--------|--------|
| Blazor WASM PWA (not Server) | Offline-first requirement mandates in-browser execution; Service Workers work natively |
| Hosted in Api (not standalone) | Single origin = no CORS; Api injects connection string from Aspire; single deploy unit |
| `IDocumentCatalog` interface in Domain | Decouples Tank's implementation from Mouse's HTTP client; both sides can be tested in isolation |
| Base64url id for document content URL | URL-safe, deterministic from blob path, no server-side mapping table required |
| Blob path as hierarchy source | No metadata database needed; hierarchy is derived from blob name at list time |
| Azurite via Aspire `RunAsEmulator()` | Podman available, Docker absent; Aspire handles container lifecycle and connection string injection |

---

## Mouse UI Decisions — DocViewer Client

**Date:** 2026-06-17  
**Author:** Mouse (Frontend Developer)  
**Status:** Implemented

---

### Offline Caching Strategy

**Decision:** Use the browser **Cache Storage API** (not IndexedDB) for all offline data.

**Rationale:**
- Cache Storage natively stores Request/Response pairs, making PDF bytes trivial to cache and retrieve with correct MIME types.
- Shares a single cache (`docviewer-api-v1`) between the service worker and the in-app JS interop module (`offline.js`), so SW-cached responses are immediately visible to the app and vice versa.
- No serialization overhead for binary PDF data (unlike IndexedDB).

**Cache layout:**

| Cache key | Content | Strategy |
|---|---|---|
| `docviewer-api-v1` `/api/collections` | JSON array of `Collection[]` | Network-first (SW) / explicit write (app) |
| `docviewer-api-v1` `/api/documents/{id}/content` | PDF binary | Cache-first (both SW and app) |

---

### Offline-Mode Semantics

**User-controlled toggle ("Live Mode" / "Offline Mode" chip in AppBar):**
- Flips `OfflineStateService.IsOfflineMode`.
- When ON: `DocumentApiClient` skips all `HttpClient` calls; reads from Cache Storage only via `OfflineJsInterop`.
- When OFF: normal cache-first or network-first calls resume.
- Designed for testing offline behavior without actually going offline.

**Real `navigator.onLine` status:**
- Reflected via JS event listeners (`online` / `offline` events) that invoke `[JSInvokable]` callbacks on `MainLayout`.
- `OfflineStateService.IsOffline = IsOfflineMode || !NavigatorOnline` — both conditions are checked.
- The real status is shown as a separate "Online/Offline" chip (green WiFi / red WiFi-Off icon + label).

**When a PDF is not in cache and the app is offline:**
- `DocumentApiClient.GetPdfAsync` returns `null`.
- `Home.razor` shows a `MudAlert` (Warning) with a message telling the user to connect and open the document once.

---

### PDF Rendering

**Decision:** `<embed type="application/pdf">` with a blob object URL.

**Rationale:**
- `<embed>` has the widest browser support for inline PDF rendering.
- Blob URLs (`URL.createObjectURL(blob)`) allow serving PDF bytes from Cache Storage directly, with no round-trip to the server on subsequent opens.
- Old blob URLs are revoked via `URL.revokeObjectURL` in `offline.js` before loading a new document, preventing memory leaks.
- No external library dependency (avoids pdf.js complexity for this scope).

---

### Service Worker Caching (Published Build)

**App shell:** unchanged Blazor PWA template behavior — caches all static assets listed in `service-worker-assets.js` on install.

**API responses (added):**
- `/api/collections` → **network-first with cache fallback** (always tries to get fresh hierarchy; falls back to cached version when offline).
- `/api/documents/*/content` → **cache-first** (PDFs are static; serve from cache immediately if available; fetch and cache on miss).

Both SW routes write to `docviewer-api-v1`, the same cache name used by `offline.js`, so SW pre-caching and in-app caching complement each other.

---

### Component Architecture

| File | Role |
|---|---|
| `Services/OfflineStateService.cs` | Singleton: offline-mode flag + navigator.onLine state + event |
| `Services/ViewerStateService.cs` | Singleton: currently-selected document + event |
| `Services/OfflineJsInterop.cs` | Singleton: ES-module wrapper for `wwwroot/js/offline.js` |
| `Services/DocumentApiClient.cs` | Scoped: typed HTTP client; respects offline state |
| `Layout/MainLayout.razor` | Theme (light+dark), AppBar with online/offline toggle + dark mode button |
| `Layout/NavMenu.razor` | `MudTreeView` of Collections→Chapters→Subchapters→Documents; skeleton loader; empty/error states |
| `Pages/Home.razor` | PDF viewer; shows `<embed>` with blob URL; cache/network chip badge |
| `wwwroot/js/offline.js` | ES module: Cache Storage reads/writes, blob URL lifecycle, navigator.onLine events |
| `wwwroot/service-worker.published.js` | Enhanced to cache API responses; network-first for collections, cache-first for PDFs |

---

### MudBlazor Conventions Used

- `MudThemeProvider` with `PaletteLight` + `PaletteDark` defined once in `MainLayout`.
- `MudSkeleton` for loading states (not spinners) in both NavMenu and Home.
- Color + Icon + Label on all status indicators (never color alone).
- `MudChip` for cache source badge ("From Cache" / "From Network") and offline-mode indicator.
- Thin components: services handle all logic; components inject and render.
- Empty state in NavMenu: icon + text message, adapts wording for offline vs. no data.

---

## ADR: Tank Storage Implementation

**Date:** 2026-06-17  
**Author:** Tank (Backend Developer)  
**Status:** Accepted

---

### Context

Tank was tasked with implementing:
1. `BlobDocumentCatalog` — real `IDocumentCatalog` against Azure Blob Storage / Azurite
2. `SampleDataSeeder` — idempotent `IHostedService` that seeds 20 sample PDFs on startup
3. Wiring `BlobServiceClient` via `Aspire.Azure.Storage.Blobs` package
4. Replacing `StubDocumentCatalog` in `Program.cs`

---

### Decisions

#### 1. Blob-ID encoding scheme

**Decision:** `id = base64url(UTF-8(blobPath))` with no padding (strip `=`).  
**Encoding:** `Convert.ToBase64String(bytes).Replace('+','-').Replace('/','_').TrimEnd('=')`  
**Decoding:** reverse replace, re-pad based on `length % 4`, `Convert.FromBase64String`  
**Rationale:** deterministic, no server-side mapping table, URL-safe for `/api/documents/{id}/content`.

#### 2. Aspire wiring (production path)

**Method:** `builder.AddAzureBlobServiceClient("blobs")` from `Aspire.Azure.Storage.Blobs` 13.4.5  
**Connection name:** `"blobs"` (matches `storage.AddBlobs("blobs")` in AppHost)  
**Config key injected by Aspire:** `ConnectionStrings__blobs`  
**Dev fallback:** `appsettings.Development.json` sets `ConnectionStrings.blobs = "UseDevelopmentStorage=true"` so `dotnet run` without Aspire works against a local Azurite.

#### 3. Azurite / SDK version note

`Azure.Storage.Blobs` 12.29.0 uses API version `2026-06-06`. Azurite 3.35.0 (latest as of 2026-06-17) fails to verify shared-key auth signatures for explicit connection strings using this API version. **Workaround:** use `UseDevelopmentStorage=true` for standalone development runs; Aspire manages the container and connection string for the full-host run. For the smoke check we used the `UseDevelopmentStorage=true` shorthand to connect directly.

#### 4. Sample data seeding approach

**Decision:** `IHostedService` (`SampleDataSeeder.cs`) using **QuestPDF Community** to generate real, viewable multi-page PDFs whose content names the collection / chapter / subchapter.  
**Idempotency:** each `BlobClient.ExistsAsync()` check before upload; blobs are never overwritten.  
**Package added:** `QuestPDF` 2026.6.0 (set `LicenseType.Community` before first use).  
**API method fixed:** QuestPDF 2026.x uses `.GeneratePdf()` (not `.GenerateAsPdf()`).

#### 5. Seeded collections and document count

| # | Collection | Shape | Chapters | Subchapters | Docs |
|---|-----------|-------|----------|-------------|------|
| 1 | Engineering Handbook | Full 3-level | Safety, Electrical Systems | Lockout-Tagout, PPE | 6 |
| 2 | Field Guides | Chapters only | Birds, Mammals | — | 4 |
| 3 | Quick References | Direct docs only | — | — | 3 |
| 4 | Legal & Compliance | Mixed (chapter + direct) | Privacy | — | 3 |
| 5 | Training Materials | Full 3-level | Module A, Module B | Lab Exercises | 4 |

**Total: 5 collections, 20 PDFs**

##### Full blob path list

```
Engineering Handbook/Safety/Lockout-Tagout/energy-control-procedures.pdf
Engineering Handbook/Safety/Lockout-Tagout/loto-checklist.pdf
Engineering Handbook/Safety/PPE/ppe-selection-guide.pdf
Engineering Handbook/Safety/PPE/respiratory-protection.pdf
Engineering Handbook/Electrical Systems/wiring-standards.pdf
Engineering Handbook/Electrical Systems/arc-flash-protection.pdf
Field Guides/Birds/waterfowl-identification.pdf
Field Guides/Birds/raptors-of-north-america.pdf
Field Guides/Mammals/large-ungulates.pdf
Field Guides/Mammals/small-mammals-guide.pdf
Quick References/emergency-contacts.pdf
Quick References/facility-map.pdf
Quick References/hazard-symbols.pdf
Legal & Compliance/gdpr-overview.pdf
Legal & Compliance/Privacy/data-retention-policy.pdf
Legal & Compliance/Privacy/cookie-policy.pdf
Training Materials/Module A/slides-module-a.pdf
Training Materials/Module A/quiz-module-a.pdf
Training Materials/Module B/Lab Exercises/lab1-safety-basics.pdf
Training Materials/Module B/Lab Exercises/lab2-equipment-operations.pdf
```

---

### Files Created / Modified

| File | Action |
|------|--------|
| `DocViewer.Api/BlobDocumentCatalog.cs` | **Created** — real `IDocumentCatalog` impl |
| `DocViewer.Api/SampleDataSeeder.cs` | **Created** — idempotent seeder, 20 PDFs |
| `DocViewer.Api/Program.cs` | **Modified** — replaced Stub, added `AddAzureBlobServiceClient`, `AddHostedService<SampleDataSeeder>` |
| `DocViewer.Api/DocViewer.Api.csproj` | **Modified** — added `Aspire.Azure.Storage.Blobs 13.4.5`, `QuestPDF 2026.6.0` |
| `DocViewer.Api/appsettings.Development.json` | **Modified** — added `ConnectionStrings.blobs = UseDevelopmentStorage=true` |

---

### Smoke Check Result

- Azurite 3.35.0 container started via Podman with `--skipApiVersionCheck --blobHost 0.0.0.0`
- `SmokeTest` console app instantiated `BlobServiceClient(UseDevelopmentStorage=true, ServiceVersion.V2024_08_04)`
- Created `documents` container, uploaded 3 sample QuestPDF-generated PDFs, listed hierarchy, downloaded and verified `%PDF` header
- Base64url roundtrip (encode → decode → compare blobPath) confirmed correct
- Container torn down after test
- **Build result:** `dotnet build DocViewer.slnx` → 0 errors, 2 pre-existing warnings (Trinity's `WithOpenApi` deprecation)

---

## ADR: Apoc Test Infrastructure Decisions

**Date:** 2026-06-17  
**Author:** Apoc (Tester / QA)  
**Status:** Implemented

---

### Context

Writing the three required test files (Domain/ModelTests.cs, Api/DocumentCatalogTests.cs, Client/DocumentTreeTests.cs) required a few infrastructure decisions about how to gain access to internal types and how to handle the container runtime dependency.

---

### Decisions

#### 1. InternalsVisibleTo for BlobDocumentCatalog (minimal visibility addition to Tank's project)

**Decision:** Added `DocViewer.Api/TestSupport.cs` containing only:
```csharp
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("DocViewer.Tests")]
```

**Rationale:** `BlobDocumentCatalog` is `internal sealed class`. The integration tests must instantiate it directly with a `BlobServiceClient` pointing at the Testcontainers Azurite. There is no other way to test the hierarchy-building logic through the public `IDocumentCatalog` surface without first obtaining an instance.

**Request to Tank:** Please keep this visibility grant permanently. If the class is ever refactored or the namespace changes, the grant file must be updated.

**What I did NOT do:** I did not edit any existing Tank files (BlobDocumentCatalog.cs, SampleDataSeeder.cs, Program.cs, appsettings.*, etc.).

---

#### 2. Azurite API version downgrade in integration tests

**Decision:** `BlobServiceClient` in tests uses `BlobClientOptions.ServiceVersion.V2024_08_04`.

**Rationale:** `Azure.Storage.Blobs` 12.29.0 defaults to API version `2026-06-06`. Azurite 3.35.0 (the latest image pulled by Testcontainers.Azurite 4.12.0) cannot verify HMAC signatures for explicit endpoint connection strings at that API version, returning `403 AuthenticationFailed`. This is the same issue Tank documented in the smoke-check notes. Downgrading to V2024_08_04 resolves the signature issue without requiring `--skipApiVersionCheck` to be baked into the container image invocation.

**Request to Tank:** Consider documenting this as a project-wide convention for test code. If Azurite ever adds 2026-06-06 support, the version pin can be removed.

---

#### 3. SkippableFact for integration tests when container runtime is absent

**Decision:** Used `Xunit.SkippableFact` 1.5.61 package. `AzuriteFixture.InitializeAsync` catches any exception during container startup and sets `IsAvailable = false` + `SkipReason`. Every integration test calls `Skip.If(!fixture.IsAvailable, fixture.SkipReason)` as its first line.

**Rationale:** The CI / developer machine may not have Podman or Docker available. Failing CI on a missing container runtime is a false negative. The suite reports skips instead of failures, making the reason visible in test output.

---

#### 4. Shared AzuriteFixture with per-test container reset

**Decision:** One Azurite container per `[Collection("Azurite")]` (xUnit `ICollectionFixture`). Each test calls `SetupAsync()` which clears all blobs from the `documents` container before uploading test-specific blobs.

**Rationale:** Starting a new Azurite container per test is prohibitively slow (~3-5 s per start). Sharing one container and resetting blob state between tests keeps total wall-clock time under 30 s. Tests in the same class run sequentially (xUnit default), preventing cross-test interference.

---

#### 5. bUnit NavMenu testing with MudBlazor in Loose JSInterop mode

**Decision:** Rendered `DocViewer.Client.Layout.NavMenu` inside a bUnit `TestContext` with:
- `ctx.JSInterop.Mode = JSRuntimeMode.Loose` — all JS interop calls succeed with defaults
- `ctx.Services.AddMudServices()` — registers MudBlazor services
- A fake `HttpMessageHandler` returning the test `Collection[]` JSON
- `WaitForAssertion(...)` with a 5 s timeout to handle async `OnInitializedAsync`

**Rationale:** MudBlazor's tree components (`MudTreeView`, `MudTreeViewItem`) use JS interop for keyboard nav and scroll. Loose mode lets these calls succeed without actual JS, making the component renderable in a headless test context. The assertions check that all collection/chapter/subchapter/document names appear in the rendered markup, covering all optional-level shapes.

---

### Test Coverage Gaps (Recommended for Future Sprints)

1. **PDF caching offline behavior** — `Home.razor` and `DocumentApiClient.GetPdfAsync()` offline path (Cache Storage read via JS). Cannot test without a real browser or a JS runtime. Recommend E2E tests (Playwright) for this scenario.

2. **Service Worker caching** — The `service-worker.published.js` network-first / cache-first strategies are untestable with xUnit. Recommend Playwright or a Jest service-worker test.

3. **Online/offline toggle integration** — The `OfflineStateService.StateChanged` flow triggering `NavMenu.LoadCollectionsAsync` after toggle is partially covered (offline-before-render tested; toggle-after-render not tested). Add a bUnit test that toggles after render and verifies the tree reloads.

4. **SampleDataSeeder** — The idempotency check (ExistsAsync before upload) is not tested. An integration test using `AzuriteFixture` that calls `SampleDataSeeder.StartAsync` and asserts all 20 blobs exist would be high value.

5. **ID encoding edge cases** — Empty string, non-UTF8 bytes. The BlobPathToId / IdToBlobPath helpers are currently exercised only indirectly through the catalog round-trip test. Dedicated unit tests (requires InternalsVisibleTo, already granted) would increase confidence.

---

#### 2026-06-17T17:51:12-04:00: Security hardening (Rai LOW findings)
**By:** Tank (Backend)
**What:** Hardened decoded document IDs by rejecting malformed, rooted, traversal, control-character, backslash, NUL, and drive-colon blob paths before blob lookup.
**What:** Marked `DocumentItem.BlobPath` with `JsonIgnore` so collections JSON omits the internal blob storage path while keeping the in-memory property.
**Why:** Rai advisory: path-traversal defense + stop leaking internal storage layout.

---

## Governance

- All meaningful changes require team consensus
- Document architectural decisions here
- Keep history focused on work, decisions focused on direction



---

## 2026-06-28 — Document cache clear command

### Add API-side document catalog caching and clear endpoint

**Date:** 2026-06-28T20:35:32-04:00  
**Author:** Tank  
**Status:** Accepted

**What:** Implemented a `CachingDocumentCatalog` decorator around `BlobDocumentCatalog`. It caches `GetCollectionsAsync` results in memory, leaves document content streaming uncached, and exposes `ClearCache()` for `POST /api/cache/clear`.

**Why:** The blob scan for the document catalog is expensive and should not run on every `/api/collections` request. A decorator keeps `BlobDocumentCatalog` focused on blob access while giving the API and AppHost dashboard command a simple cache reset hook.

### Clear document cache dashboard command

**Date:** 2026-06-28T20:35:32-04:00  
**Author:** Trinity  
**Status:** Accepted

**Decision:** Use Aspire 13.4.6 `WithHttpCommand` on the `docviewer-api` AppHost resource for the dashboard command instead of a custom `WithCommand` callback.

**Rationale:** `WithHttpCommand` is available in Aspire.Hosting 13.4.6 and directly models this command as an HTTP POST to the API resource endpoint. The command targets the named `http` endpoint, uses command name `clear-cache`, display name `Clear Document Cache`, icon `Delete`, and includes a confirmation prompt before invoking `POST /api/cache/clear`.

**Validation:** `dotnet build DocViewer.AppHost\DocViewer.AppHost.csproj` succeeded with 0 warnings and 0 errors.

### 2026-06-18T01:00:00Z — Document DocViewer as hosted-WebAssembly; affirm single Aspire app resource

**Author:** Trinity (Lead/Architect)  
**Status:** Accepted

**What:** Authored `README.md` and `docs/architecture.md` (C4 container view, project-reference graph, domain class diagram, blob layout, hosted-WASM rationale, request/offline sequence diagram, API contract). Documented and affirmed that `DocViewer.Client` (Blazor WASM) is intentionally **not** a separate Aspire `AddProject<>` resource: a standalone WASM app is just static files with no process to model, so `DocViewer.Api` references the client, merges its static web assets, and serves them via `MapStaticAssets()` + `MapFallbackToFile("index.html")` alongside the `/api/*` minimal API. All 5 Mermaid diagrams validated by rendering to SVG with `@mermaid-js/mermaid-cli`.

**Why:** The hosted model gives same-origin (no CORS), one deployable unit, and one endpoint/log/telemetry stream in the Aspire dashboard, while keeping the API independently consumable. The trade-off (UI and API scale/deploy together) is documented, along with when to split (independent scaling or CDN-fronted static site, then add CORS and a static-site resource). Also recorded the implementation guard: use `MapStaticAssets()` alone — adding `UseBlazorFrameworkFiles()` collides with the `/_framework/*` endpoints and 500s every framework file.


---

## Decision: Cache Visibility Demo

**Date:** 2026-06-28  
**Author:** Mouse  
**Status:** Accepted

Decision: make the browser Cache Storage API (`docviewer-api-v1`) directly visible in the Blazor UI by enumerating cached PDF request keys under `/api/documents/{id}/content` from `offline.js` and exposing them through `OfflineJsInterop.GetCachedDocumentIdsAsync()`.

Rationale:
- The demo needs proof that simulated-offline mode does not hit the network and only PDFs already present in Cache Storage are available.
- A `/cache` page lists every catalog document with a cache chip, while the folder tree shows a per-document cached/not-cached badge.
- When `OfflineStateService.IsOffline` is true, uncached tree documents use `MudTreeViewItem.Disabled` plus a selection guard and gray styling so they cannot be opened.
- The earlier server-side document cache and Aspire clear-cache command approach was reverted; the accepted implementation visualizes the existing browser offline cache instead of adding an API catalog cache.

Validation:
- `dotnet build DocViewer.Client\DocViewer.Client.csproj` succeeded.
- `dotnet build` succeeded.
- `dotnet test --no-build` passed 44/44 tests.

---

## 2026-06-28 — Navigation recovery and browser document cache clearing

### Make app destinations explicit and preserve viewer return

**Date:** 2026-06-28T21:42-04:00  
**Author:** Mouse  
**Status:** Accepted

**Decision:** Treat `/` (`Document Viewer`) and `/cache` (`Cache Status`) as explicit peer destinations in `NavMenu`. Selecting an available document updates `ViewerState` and navigates to `/`; `Home` opens the already-selected document when mounted so returning from `/cache` preserves the selection.

**Why:** stacyh3 could become stuck on the Cache Status page with no obvious route back to the viewer. The app needs a direct way back to `/` and document selection should survive route changes.

### Clear cached PDF entries from Cache Status

**Date:** 2026-06-28T21:42-04:00  
**Author:** Mouse  
**Status:** Accepted

**Decision:** Add a Clear Cache action to `/cache` that confirms with the user, clears only `/api/documents/{id}/content` entries from Cache Storage `docviewer-api-v1` through `offline.js` `clearDocumentCache()` and `OfflineJsInterop.ClearDocumentCacheAsync()`, reports status with Snackbar, and refreshes the cache list.

**Why:** The demo needs a user-visible way to reset the browser PDF cache while preserving `/api/collections` so the offline catalog remains available.

**Validation:** Coordinator verified live with Playwright that nav recovery and clear-cache work, including cached PDF count changing from 20 to 0. Full validation was clean: solution build passed and `dotnet test DocViewer.Tests\DocViewer.Tests.csproj` passed 44 tests.

---

## 2026-06-28 — Navigation tree spacing and live cache badges

### Keep the navigation tree divider from flex-growing

**Date:** 2026-06-28T22:07-04:00  
**Author:** Mouse  
**Status:** Accepted

**Decision:** Add `.nav-tree-divider { flex: 0 0 auto; }` so the MudDivider between drawer controls and the document tree cannot grow inside the drawer column flex layout.

**Why:** The divider was taking excess flex space and creating a large whitespace gap above the tree. The drawer should keep the tree visually close to the controls; coordinator verification measured the corrected gap at about 9px.

### Refresh browser-cache badges reactively

**Date:** 2026-06-28T22:07-04:00  
**Author:** Mouse  
**Status:** Accepted

**Decision:** Add `OfflineStateService.DocumentCacheChanged`, fire it after `DocumentApiClient.GetPdfAsync` caches a PDF and after `SyncService` caches PDFs during Sync All, and have `NavMenu` plus `CacheStatus` refresh cache state from that event.

**Why:** Tree and cache-page badges previously stayed stale until manual refresh. Opening a document or running Sync All should immediately update visible cached/not-cached state.

**Validation:** Coordinator verified live with Playwright that the drawer gap is about 9px and the `gdpr-overview` tree badge flips to Cached on open. Full validation was clean: solution build passed and 44 tests passed.

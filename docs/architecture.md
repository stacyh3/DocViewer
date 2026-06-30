# DocViewer — Architecture

This document describes how DocViewer is structured and why. It complements the
[README](../README.md), which covers features and how to run the app.

DocViewer is a **.NET 10 + .NET Aspire** application that browses PDF documents
held in Azure Blob Storage and renders them in a **Blazor WebAssembly** PWA. The
key design decision — covered in detail below — is that the Blazor client is
**hosted by the API** rather than being a separate Aspire resource.

---

## 1. System / container view (C4-ish)

At runtime there are three moving parts: the user's **browser**, the
**`docviewer-api`** process (which serves the UI *and* the API), and the
**Azurite** storage emulator. The **Aspire AppHost** orchestrates the two
server-side resources but is not itself in the request path.

```mermaid
flowchart TB
    User["User / Browser<br/>installable PWA"]

    subgraph AppHost["DocViewer.AppHost — Aspire orchestrator"]
        direction TB
        Api["docviewer-api<br/>ASP.NET Core host<br/>• serves Blazor WASM static files<br/>• exposes /api/* minimal API"]
        Storage["storage → blobs<br/>Azurite emulator<br/>(Podman/Docker container)"]
    end

    User -->|"1 GET / (HTML + WASM runtime + assemblies)"| Api
    User -->|"2 GET /api/collections (JSON tree)"| Api
    User -->|"3 GET /api/documents/{id}/content (PDF)"| Api
    Api -->|"BlobServiceClient (conn string injected by Aspire)"| Storage

    AppHost -.->|"WithReference(blobs) + WaitFor(blobs)"| Storage
```

Notes:

- The AppHost defines the emulator with
  `AddAzureStorage("storage").RunAsEmulator()` and adds a `blobs` resource on it.
- `docviewer-api` is the **only** `AddProject<>` resource. It is configured with
  `WithExternalHttpEndpoints()` (so the dashboard surfaces a clickable UI link),
  `WithReference(blobs)` (injects the connection string via service discovery),
  and `WaitFor(blobs)` (storage is healthy before the app starts).
- The dev endpoints are **https://localhost:7205** and **http://localhost:5276**.

---

## 2. Components and project references

The solution has 6 projects. Arrows below are **project references** (compile-time
dependencies); they are not network calls.

```mermaid
flowchart TD
    AppHost["DocViewer.AppHost<br/><i>Aspire orchestrator</i>"]
    Api["DocViewer.Api<br/><i>ASP.NET Core host + API</i>"]
    Client["DocViewer.Client<br/><i>Blazor WASM PWA</i>"]
    Domain["DocViewer.Domain<br/><i>models + IDocumentCatalog</i>"]
    ServiceDefaults["DocViewer.ServiceDefaults<br/><i>Aspire defaults</i>"]
    Tests["DocViewer.Tests<br/><i>xUnit + bUnit</i>"]

    AppHost --> Api
    AppHost -. "ServiceDefaults (not an Aspire resource)" .-> ServiceDefaults
    Api --> ServiceDefaults
    Api --> Domain
    Api --> Client
    Client --> Domain
    Tests --> Domain
    Tests --> Api
    Tests --> Client
```

| Project | Role | Depends on |
| --- | --- | --- |
| **DocViewer.AppHost** | Aspire app host. Declares the Azurite emulator and the `docviewer-api` resource and wires them together. | Api (Aspire resource), ServiceDefaults (build-only) |
| **DocViewer.ServiceDefaults** | Cross-cutting Aspire defaults: OpenTelemetry traces/metrics, `/health` + `/alive` checks, service discovery, HTTP resilience. Referenced by service projects. | — |
| **DocViewer.Domain** | Pure domain: the `Collection/Chapter/Subchapter/DocumentItem` records and the `IDocumentCatalog` interface. No infrastructure dependencies. | — |
| **DocViewer.Api** | The single server process. Serves the client's static assets and implements the HTTP API. Storage access via `BlobDocumentCatalog`; startup seeding via `SampleDataSeeder`. | ServiceDefaults, Domain, **Client** |
| **DocViewer.Client** | Blazor WASM PWA. MudBlazor tree + PDF viewer, offline cache (`OfflineJsInterop` + `js/offline.js`), online/offline toggle, typed `DocumentApiClient`. | Domain |
| **DocViewer.Tests** | Test suite (domain model, Azurite integration, bUnit components). | Domain, Api, Client |

The critical edge is **`DocViewer.Api → DocViewer.Client`**: by referencing the
WASM project, the API's build merges the client's static web assets into its own
static-asset manifest, which is what lets the API serve the UI. See §5.

---

## 3. Domain model

The hierarchy is **Collection → Chapter → Subchapter → DocumentItem**, where
**chapters and subchapters are both optional levels**. Documents can hang directly
off a collection or a chapter, or sit two levels deep under a subchapter.

```mermaid
classDiagram
    class Collection {
        +string Name
        +IReadOnlyList~Chapter~ Chapters
        +IReadOnlyList~DocumentItem~ Documents
    }
    class Chapter {
        +string Name
        +IReadOnlyList~Subchapter~ Subchapters
        +IReadOnlyList~DocumentItem~ Documents
    }
    class Subchapter {
        +string Name
        +IReadOnlyList~DocumentItem~ Documents
    }
    class DocumentItem {
        +string Id
        +string Name
        +string BlobPath
        +long SizeBytes
    }
    class IDocumentCatalog {
        <<interface>>
        +GetCollectionsAsync() IReadOnlyList~Collection~
        +GetDocumentContentAsync(id) Stream?
    }

    Collection "1" o-- "0..*" Chapter : Chapters
    Collection "1" o-- "0..*" DocumentItem : direct Documents
    Chapter "1" o-- "0..*" Subchapter : Subchapters
    Chapter "1" o-- "0..*" DocumentItem : direct Documents
    Subchapter "1" o-- "0..*" DocumentItem : Documents
    IDocumentCatalog ..> Collection : returns
    IDocumentCatalog ..> DocumentItem : streams
```

Details:

- `DocumentItem.Id` is the **base64url of the blob path** — a URL-safe handle the
  client passes back to fetch content (see §6).
- `DocumentItem.BlobPath` is marked `[JsonIgnore]`, so the internal storage path is
  **never serialized to the browser**; the client only ever sees `Id`, `Name`, and
  `SizeBytes`.
- The records are immutable; `BlobDocumentCatalog` uses private mutable builder
  types only while aggregating the tree, then emits the immutable records.
- `IDocumentCatalog` is the single seam between the API and storage, which is what
  makes the catalog unit-testable and the storage backend swappable.

---

## 4. Blob storage layout and seeded data

There is one blob container, **`documents`**. The hierarchy is encoded entirely in
the blob name (path segments); there is no database.

```
documents/{Collection}/{Chapter?}/{Subchapter?}/{file}.pdf
```

`BlobDocumentCatalog.GetCollectionsAsync` lists the container and groups blobs by
segment count:

| Segments | Example | Maps to |
| :---: | --- | --- |
| 2 | `Quick References/facility-map.pdf` | Document **directly** under a collection |
| 3 | `Field Guides/Birds/raptors-of-north-america.pdf` | Document under a **chapter** (no subchapter) |
| 4 | `Engineering Handbook/Safety/PPE/ppe-selection-guide.pdf` | Document under a **subchapter** |

Within a level, collections, chapters, subchapters, and documents are sorted
case-insensitively for stable rendering.

### Seeded sample collections

`SampleDataSeeder` (a hosted service) generates real PDFs with QuestPDF and uploads
them on startup. Seeding is **idempotent** — existing blobs are skipped, so
restarts are safe. The 5 collections deliberately cover every optional shape:

| Collection | Direct docs | Chapters | Subchapters | Shape exercised |
| --- | :---: | :---: | :---: | --- |
| **Engineering Handbook** | – | Safety, Electrical Systems | Lockout-Tagout, PPE (under Safety) | 4-level branch **and** 3-level branch in one collection |
| **Field Guides** | – | Birds, Mammals | – | Chapters only |
| **Quick References** | 3 | – | – | Flat (documents at root) |
| **Legal & Compliance** | 1 (GDPR Overview) | Privacy | – | Mixed: direct doc + chapter |
| **Training Materials** | – | Module A, Module B | Lab Exercises (under Module B) | Subchapter on one branch only |

---

## 5. Hosted WebAssembly — why the API serves the UI

> **The short version:** a standalone Blazor WebAssembly app is just static files,
> so there is no process for Aspire to launch. We use the standard
> **ASP.NET Core hosted WebAssembly** pattern: the API serves the WASM app and the
> API from one origin. This is correct and intentional — not a missing wire-up.

### Why the client is *not* a separate AppHost resource

A standalone Blazor WebAssembly project has **no server process of its own**. After
it builds, it is nothing but a bundle of static files — the WASM runtime, the .NET
assemblies, JavaScript, CSS, and `index.html`. Aspire's `AddProject<T>` models a
**running process / service**: something with endpoints, health, logs, and a
lifecycle. There is no process to model for a folder of static files, so there is
nothing for the AppHost to start as its own resource.

Instead, DocViewer uses the standard **ASP.NET Core hosted WebAssembly** pattern:

1. `DocViewer.Api` references `DocViewer.Client`.
2. The build merges the client's **static web assets** (including the WASM runtime
   under `/_framework`) into the API host's static-asset manifest.
3. The API serves them with `app.MapStaticAssets()`, and any non-API route falls
   back to the SPA via `app.MapFallbackToFile("index.html")`.
4. The browser downloads the WASM app from the API and runs it **client-side**; the
   **same** API answers the `/api/*` calls.

> **Implementation note:** `MapStaticAssets()` is used **alone** — do **not** also
> call `UseBlazorFrameworkFiles()`. The latter registers its own `/_framework/*`
> middleware that collides with the `MapStaticAssets()` endpoints and makes every
> framework file return 500. `MapStaticAssets()` is the correct .NET 9+ way to
> serve a referenced WASM client's assets.

### Why this makes sense here

- **Same origin → no CORS.** UI and API share one origin, so there is no
  cross-origin configuration and no second public endpoint to secure.
- **One deployable unit, one endpoint.** Aspire shows a single `docviewer-api`
  resource with one set of logs and telemetry — a simpler topology to operate.
- **The API is still independently consumable.** `/api/collections` and
  `/api/documents/{id}/content` are ordinary HTTP endpoints; nothing about hosting
  the UI couples a *consumer* to the browser app.

### The honest trade-off, and when you'd split

The UI and API **deploy and scale together** — they are coupled. For this app that
is exactly what you want. If you later needed to **scale the UI independently**, or
to front the WASM app with a **CDN / separately-hosted static site**, you would:

1. Stop hosting the client from the API (drop the project reference and the
   fallback), publish the WASM app as its own static site, and
2. Add **CORS** on the API for the UI's origin.

**Only then** would modeling the UI as its own resource make sense — and even then
it would typically be a static-site/CDN resource, not an `AddProject<>` process.
Until that requirement exists, the hosted model is the simpler, correct choice.

So in the Aspire dashboard you see **one** app resource (`docviewer-api`) that is
**both** the UI host and the API. That is by design.

---

## 6. API contract

Two endpoints, both `GET`, defined as minimal APIs in `DocViewer.Api/Program.cs`.

### `GET /api/collections`

Returns the full hierarchy as `Collection[]` (JSON). `DocumentItem.BlobPath` is
omitted from the payload (`[JsonIgnore]`); each document carries an opaque `Id`.

### `GET /api/documents/{id}/content`

Streams the PDF for a document. Responses:

- **200** `application/pdf` — the blob streamed from storage.
- **404** — unknown `id`, malformed `id`, or missing blob.

### The `id` scheme (base64url)

`id` is the **base64url** encoding of the blob path (standard base64 with `+`→`-`,
`/`→`_`, and `=` padding trimmed). This makes the storage path safe to embed in a
URL segment without exposing it as readable text.

On the way back in, `IdToBlobPath` reverses the transform **and validates** the
decoded path before it touches storage: it rejects `..`, leading slashes,
backslashes, control characters, and drive-letter colons. This guards against path
traversal — only well-formed, container-relative paths are accepted.

---

## 7. Request flow and offline caching

The PWA caches three things into the browser **Cache Storage** (cache name
`docviewer-api-v1`, shared by the service worker and the `js/offline.js` interop
module): the app shell, the `/api/collections` JSON, and each PDF you open.

Two layers cooperate:

- **`OfflineStateService`** tracks two booleans: `IsOfflineMode` (the user's forced
  toggle) and `NavigatorOnline` (the real `navigator.onLine`). `IsOffline` is true
  when **either** forced offline **or** the browser reports no network.
- **`DocumentApiClient`** chooses the data source based on `IsOffline`: when
  offline it reads from cache only; when online it fetches network-first for the
  collection list and cache-first for PDFs, caching results for later.

```mermaid
sequenceDiagram
    actor U as User
    participant App as Blazor WASM app
    participant State as OfflineStateService
    participant SW as Service Worker / Cache Storage
    participant Api as docviewer-api
    participant Blob as Azurite (blobs)

    Note over U,Blob: Bootstrap
    U->>Api: GET / (index.html + WASM runtime + assemblies)
    Api-->>U: static assets (cached as app shell by SW)
    App->>App: WASM boots, MudBlazor renders

    Note over U,Blob: Online — open a document
    App->>State: IsOffline?
    State-->>App: false (online)
    App->>Api: GET /api/collections
    Api->>Blob: list "documents" container
    Blob-->>Api: blob names
    Api-->>App: Collection[] (JSON)
    App->>SW: cache collections
    U->>App: click a PDF
    App->>SW: cache hit for this PDF?
    alt cached
        SW-->>App: cached PDF bytes
        App-->>U: render PDF (chip: "From Cache")
    else not cached
        App->>Api: GET /api/documents/{id}/content
        Api->>Blob: download blob (base64url id → path)
        Blob-->>Api: PDF stream
        Api-->>App: 200 application/pdf
        App->>SW: store PDF in cache
        App-->>U: render PDF (chip: "From Network")
    end

    Note over U,Blob: Offline (toggle on, or no network)
    U->>App: toggle "Offline Mode"
    App->>State: ToggleOfflineMode()
    App->>SW: getCollections() from cache only
    SW-->>App: cached Collection[]
    U->>App: open a previously viewed PDF
    App->>SW: tryGetPdf(id) — cache only
    alt previously cached
        SW-->>App: cached PDF bytes
        App-->>U: render PDF (chip: "From Cache")
    else never opened online
        SW-->>App: null
        App-->>U: "not available offline — connect and open once to cache"
    end
```

Key behaviors:

- **App shell** is cache-first in the published service worker, with SPA-navigation
  misses served `index.html`.
- **`/api/collections`** is **network-first** (fresh when possible, cached fallback
  when offline).
- **PDF content** is **cache-first** (large files; serve from cache when present).
- The dev `service-worker.js` is a no-op pass-through so code changes are never
  masked by caching; the real caching logic lives in `service-worker.published.js`,
  which ships only in `publish`.
- Blob object URLs created for the `<embed>` viewer are **revoked** when a new
  document loads or the component disposes, to avoid memory leaks.

---

## 8. Cross-cutting: observability and resilience

`DocViewer.ServiceDefaults` is referenced by the service projects and wires up:

- **OpenTelemetry** — ASP.NET Core, HttpClient, and runtime traces/metrics
  surfaced in the Aspire dashboard.
- **Health checks** — `/health` (all checks) and `/alive` (liveness).
- **Service discovery** — used to resolve the Aspire-injected `blobs` connection.
- **HTTP resilience** — standard retry/circuit-breaker handlers on outbound
  `HttpClient`s.

The Azurite connection string is the well-known **public** emulator credential and
is safe to commit; under Aspire it is injected automatically via the `blobs`
reference, and for standalone API runs it can be supplied as
`ConnectionStrings__blobs`.

# DocViewer

DocViewer is a .NET 10 + .NET Aspire sample that browses and reads PDF documents
stored in Azure Blob Storage. It presents a hierarchical document library
(**Collection → Chapter → Subchapter → Document**) as a navigable tree, renders
the selected PDF inline, and works **offline** as an installable Progressive Web
App (PWA).

The UI is a **Blazor WebAssembly** front end built with **MudBlazor 9.5**. It is
served by the **ASP.NET Core API** (a single hosted-WebAssembly app), and storage
runs locally on the **Azurite** emulator, which Aspire starts for you in a
Podman/Docker container. Press play and you get sample PDFs, a folder tree, a PDF
viewer, and an online/offline toggle — no cloud account required.

---

## Features

- **PDF library backed by Azure Blob Storage** — documents live in the `documents`
  blob container; locally the **Azurite** emulator stands in for Azure, started
  automatically by Aspire (no Azure subscription needed).
- **Hierarchical folder tree (MudBlazor)** — a `MudTreeView` renders the
  Collection → Chapter → Subchapter → Document hierarchy in a persistent drawer,
  with per-document **Cached / Not Cached** badges. In offline mode, documents
  that aren't cached are greyed out and disabled so you can't open them.
- **Optional hierarchy levels** — chapters and subchapters are both optional, so a
  collection can hold documents directly, or nest them one or two levels deep, or
  mix both. The hierarchy is derived purely from blob path segments.
- **Click-to-view PDF** — selecting a document streams its bytes from blob storage
  and renders the PDF inline in the browser.
- **Offline caching (PWA)** — a service worker plus a JS interop module cache the
  app shell, the collection list, and any PDF you open into the browser **Cache
  Storage**, so previously viewed documents stay available with no network. The
  service worker uses `skipWaiting` + `clients.claim` so a rebuilt app activates on
  the next reload instead of getting stuck behind a stale shell.
- **Sync All** — a one-click header button pre-caches every document for offline
  use, with live progress; great for prepping a demo before going offline.
- **Cache Status page** — a dedicated `/cache` view lists every document with its
  cache state and a count, and a **Clear Cache** button (with confirmation) empties
  the offline PDF cache on demand. Switch between it and the **Document Viewer**
  from the drawer; cache badges update live as documents are cached or cleared.
- **Online/Offline toggle** — a header control forces "offline mode" (no network
  calls) so you can demonstrate cached behavior on demand; a separate live chip
  reflects the browser's real `navigator.onLine` status.
- **Light/dark theme** — MudBlazor theme toggle in the app bar.
- **Seeded sample data** — 5 collections of real, viewable PDFs (generated with
  QuestPDF) are seeded into Azurite on first run. Seeding is idempotent.
- **Built on .NET 10 + Aspire** — Aspire orchestrates the emulator and the app,
  with OpenTelemetry, health checks, and service discovery from a shared
  ServiceDefaults project, and a dashboard for logs and traces.

---

## Prerequisites

- **.NET 10 SDK**
- **.NET Aspire CLI** (`aspire`) — install with `dotnet tool install -g aspire.cli`
  if you don't have it.
- **Podman or Docker** — required to run the Azurite storage emulator container.

---

## Run it

From the repository root:

```bash
aspire start
```

This builds the solution, starts the Azurite emulator container, launches the API
(which also serves the UI), seeds the sample PDFs, and opens the **Aspire
dashboard**. From the dashboard, open the `docviewer-api` endpoint:

- **https://localhost:7205**
- **http://localhost:5276**

To stop everything:

```bash
aspire stop
```

> In the Aspire dashboard you will see **one** app resource named `docviewer-api`
> that is **both** the UI host and the HTTP API, plus the `storage` emulator. That
> single-app topology is intentional — see
> [Architecture at a glance](#architecture-at-a-glance).

### Run the tests

```bash
dotnet test DocViewer.Tests\DocViewer.Tests.csproj
```

The suite (xUnit + bUnit, 44 tests) covers the domain model, the blob-backed
catalog against a live Azurite container, and bUnit component tests for the
navigation tree. The Azurite integration tests **skip cleanly** when no container
runtime is available, so they never fail the build on a machine without
Podman/Docker.

---

## Project layout

The solution (`DocViewer.slnx`) contains 6 projects:

| Project | Purpose |
| --- | --- |
| **DocViewer.AppHost** | Aspire orchestrator. Defines the Azurite `storage` emulator and the `docviewer-api` app resource, and wires the blob reference into the API. |
| **DocViewer.ServiceDefaults** | Shared Aspire defaults: OpenTelemetry, health checks, service discovery, HTTP resilience. |
| **DocViewer.Domain** | Domain model (`Collection`, `Chapter`, `Subchapter`, `DocumentItem`) and the `IDocumentCatalog` abstraction. No infrastructure. |
| **DocViewer.Api** | ASP.NET Core host. Serves the Blazor WASM client's static files **and** exposes the minimal HTTP API. Reads/writes blobs via `BlobDocumentCatalog`; seeds sample PDFs via `SampleDataSeeder`. |
| **DocViewer.Client** | Blazor WebAssembly PWA front end (MudBlazor tree, PDF viewer, offline caching, online/offline toggle). |
| **DocViewer.Tests** | xUnit + bUnit test suite: domain, Azurite integration, and component tests. |

---

## Sample collections

The seeder (`DocViewer.Api/SampleDataSeeder.cs`) creates 5 collections that, taken
together, exercise every shape of the optional hierarchy:

| Collection | Direct docs | Chapters | Subchapters | Demonstrates |
| --- | :---: | :---: | :---: | --- |
| **Engineering Handbook** | – | ✅ Safety, Electrical Systems | ✅ Lockout-Tagout, PPE (under Safety) | Full 3-level **and** chapter-only within one collection |
| **Field Guides** | – | ✅ Birds, Mammals | – | Chapters only, no subchapters |
| **Quick References** | ✅ 3 docs | – | – | Flat collection, documents at the root |
| **Legal & Compliance** | ✅ GDPR Overview | ✅ Privacy | – | Mixed: a direct doc next to a chapter |
| **Training Materials** | – | ✅ Module A, Module B | ✅ Lab Exercises (under Module B) | Chapters + a subchapter on one branch only |

---

## Architecture at a glance

```mermaid
flowchart LR
    Browser["Browser PWA<br/>Blazor WASM + MudBlazor"]

    subgraph Aspire["Aspire AppHost (orchestrator)"]
        Api["docviewer-api<br/>ASP.NET Core<br/>(serves UI + /api/*)"]
        Storage["storage<br/>Azurite emulator<br/>(Podman/Docker container)"]
    end

    Browser -->|"GET / → index.html + WASM"| Api
    Browser -->|"GET /api/collections, /api/documents/{id}/content"| Api
    Api -->|"BlobServiceClient"| Storage
```

The same `docviewer-api` process **hosts the WebAssembly UI and answers the API
calls** — so the UI and API share one origin (no CORS) and deploy as a single
unit. The Blazor client has no server process of its own (after build it is just
static files), which is exactly why it is **not** a separate Aspire resource.

For the full architecture — C4 container view, project-reference graph, domain
class diagram, blob layout, the hosted-WebAssembly rationale, the request/offline
sequence diagram, and the API contract — see
**[docs/architecture.md](docs/architecture.md)**.

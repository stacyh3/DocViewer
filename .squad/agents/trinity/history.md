# Project Context

- **Owner:** stacyh3
- **Project:** DocViewer — a Progressive Web App that browses PDF documents stored in Azure Storage (Azurite emulator), organized into collections / chapters / subchapters, with a folder hierarchy view, in-app PDF viewing, local offline caching, and an online/offline toggle for testing.
- **Stack:** .NET 10, .NET Aspire, Blazor (WebAssembly PWA — to be confirmed by architecture), MudBlazor UI, Azure Blob Storage via Azurite, Podman as container runtime.
- **Created:** 2026-06-17

## Learnings

<!-- Append new learnings below. Each entry is something lasting about the project. -->
- Docker Desktop is NOT installed on this machine; Podman 5.8.2 is available. Aspire uses the container runtime to run Azurite via `RunAsEmulator()`.
- MudBlazor skill at `.squad/skills/mudblazor/SKILL.md` documents Blazor Server conventions, but DocViewer's offline/PWA requirement points to standalone Blazor WebAssembly.
- 2026-06-17T17:51:12-04:00 — Shipped a complete, verified DocViewer PWA: build 0/0, 44 tests green, E2E smoke verified.

- 2026-06-28T20:35:32-04:00 — Added an Aspire dashboard command on `docviewer-api` using Aspire 13.4.6 `WithHttpCommand` to invoke `POST /api/cache/clear` with command name `clear-cache` and display name `Clear Document Cache`.

- 2026-06-28T20:59:26-04:00 — The server-side document cache, `/api/cache/clear`, and Aspire `WithHttpCommand` clear-cache feature were reverted; the accepted direction is to visualize the browser offline cache directly instead.

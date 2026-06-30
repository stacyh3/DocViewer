# Project Context

- **Owner:** stacyh3
- **Project:** DocViewer — PWA PDF browser/viewer over Azure Storage (Azurite), organized into collections/chapters/subchapters, with folder tree, in-app viewing, offline caching, and an online/offline toggle.
- **Stack:** .NET 10, .NET Aspire, Blazor WebAssembly PWA, MudBlazor, Azure Blob Storage via Azurite, Podman container runtime.
- **Created:** 2026-06-17

## Learnings

<!-- Append new learnings below. Each entry is something lasting about the project. -->
- Aspire runs Azurite via `AddAzureStorage(...).RunAsEmulator()`; the container runtime here is Podman (no Docker Desktop).
- Collections/chapters/subchapters are modeled as blob prefixes; chapters and subchapters are optional.
- 2026-06-17T17:51:12-04:00 — Shipped a complete, verified DocViewer PWA: build 0/0, 44 tests green, E2E smoke verified.

- 2026-06-28T20:35:32-04:00 — Added API-side document catalog caching via `CachingDocumentCatalog` and exposed `POST /api/cache/clear` so Aspire can invalidate cached catalog scans without caching PDF streams.

# Project Context

- **Owner:** stacyh3
- **Project:** DocViewer — PWA PDF browser/viewer over Azure Storage (Azurite), organized into collections/chapters/subchapters, with folder tree, in-app viewing, offline caching, and an online/offline toggle.
- **Stack:** .NET 10, .NET Aspire, Blazor WebAssembly PWA, MudBlazor, Azure Blob Storage via Azurite. Tests with xUnit/bUnit.
- **Created:** 2026-06-17

## Learnings

<!-- Append new learnings below. Each entry is something lasting about the project. -->
- Chapters and subchapters are optional — the hierarchy must handle collections with missing levels.
- 2026-06-17T17:51:12-04:00 — Shipped a complete, verified DocViewer PWA: build 0/0, 44 tests green, E2E smoke verified.

- 2026-06-28T20:35:32-04:00 — Added `DocViewer.Tests\Api\CachingDocumentCatalogTests.cs` to validate document catalog cache behavior and clear-cache invalidation; final solution validation passed with 46 tests.

# Project Context

- **Owner:** stacyh3
- **Project:** DocViewer — PWA PDF browser/viewer over Azure Storage (Azurite), organized into collections/chapters/subchapters, with folder tree, in-app viewing, offline caching, and an online/offline toggle.
- **Stack:** .NET 10, .NET Aspire, Blazor WebAssembly PWA, MudBlazor, Azure Blob Storage via Azurite.
- **Created:** 2026-06-17

## Learnings

<!-- Append new learnings below. Each entry is something lasting about the project. -->
- MudBlazor conventions live in `.squad/skills/mudblazor/SKILL.md`.
- 2026-06-17T17:51:12-04:00 — Shipped a complete, verified DocViewer PWA: build 0/0, 44 tests green, E2E smoke verified.

- 2026-06-28T20:59:26-04:00 — Surfaced the browser offline cache in UI: `offline.js` enumerates cached `/api/documents/{id}/content` entries, `/cache` shows cached status, and the nav tree badges plus disables uncached documents while offline; validation passed with 44 tests.

- 2026-06-28T21:42-04:00 — Fixed navigation recovery from Cache Status and added user-facing browser PDF cache clearing: `/` and `/cache` are explicit nav destinations, selected docs return to the viewer, and Clear Cache removes document-content entries from `docviewer-api-v1`; Playwright verified nav plus 20→0 clear, build was clean, and 44 tests passed.

- 2026-06-28T22:07-04:00 — Fixed drawer tree spacing and live cache badge refresh: `.nav-tree-divider` no longer flex-grows, `DocumentCacheChanged` fires after PDF caching and Sync All, and `NavMenu`/`CacheStatus` update cached state reactively; Playwright verified ~9px gap plus `gdpr-overview` flipping to Cached, build was clean, and 44 tests passed.

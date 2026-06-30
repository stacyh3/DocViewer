# RAI Audit Trail

> Append-only evidence log. Entries are redacted — never contains raw secrets or harmful content.

<!-- Rai appends findings below -->

---

## RAI Review — 2026-06-17

**Reviewer:** Rai (Responsible AI Reviewer)
**Requested by:** stacyh3
**Verdict:** 🟡 Yellow — advisory only; no blockers for local dev demo

### Scope
First build of DocViewer (.NET 10 + Aspire Blazor WASM PWA with Azurite blob storage).
Files reviewed: `DocViewer.Api/{BlobDocumentCatalog.cs, SampleDataSeeder.cs, Program.cs, appsettings*.json}`,
`DocViewer.Client/{Services/*, Layout/MainLayout.razor, Layout/NavMenu.razor, Pages/Home.razor, wwwroot/js/offline.js, wwwroot/service-worker.published.js}`,
`DocViewer.Domain/{Models.cs, IDocumentCatalog.cs}`, `DocViewer.AppHost/AppHost.cs`.

### Findings

| # | Severity | Category | File | Summary |
|---|----------|----------|------|---------|
| 1 | LOW | Injection / Path traversal | `BlobDocumentCatalog.cs` L83-98 | Decoded blob path not validated before `GetBlobClient()` |
| 2 | LOW | Security posture | `Models.cs` L7 + `/api/collections` | Internal blob storage path exposed in API response |

**Finding 1 (LOW) — Unvalidated blob path after base64url decode**
`IdToBlobPath(id)` decodes any base64url string the caller supplies; the result is passed directly to `GetBlobClient(blobPath)` with no allow-list check. An attacker who can reach the API could craft an ID that decodes to an arbitrary path within the `documents` container (e.g., a blob not listed in the catalog). Azure Blob Storage container boundaries prevent cross-container traversal, and the content-type is hardcoded to `application/pdf`, so exploitability is limited. Demo context further reduces risk. Recommended fix: after decoding, validate the path matches expected patterns (e.g., only alphanumeric segments separated by `/`, ending in `.pdf`) before calling the blob client.

**Finding 2 (LOW) — Internal storage path serialized to client**
`DocumentItem.BlobPath` (container-relative Azure Blob path) is included in the JSON response of `/api/collections`. This exposes internal storage topology to any client. For a demo it is harmless; for production it is unnecessary information leakage. Recommended fix: mark `BlobPath` as `[JsonIgnore]` or use a dedicated API DTO that omits it.

### Cleared

- **Credentials/Secrets:** `appsettings.Development.json` contains `"UseDevelopmentStorage=true"` (Azurite well-known public emulator credential). `AppHost.cs` uses `.RunAsEmulator()`. No real keys, tokens, or passwords anywhere. ✅ Clear.
- **Content safety / PII:** Seeded documents are all generic, professional-domain placeholder PDFs (engineering, field guides, training materials). No real personal data; no harmful, discriminatory, or sensitive content. ✅ Clear.
- **Client XSS / blob-URL safety:** `offline.js` creates blob URLs only via `URL.createObjectURL(blob)` from verified API responses — not from user-supplied input. `<embed src="@_pdfUrl">` always receives a `blob:` URL, not a remote URL. Service worker caches only same-origin API routes. No unsafe `innerHTML`, `eval`, or `dangerouslySetInnerHTML` patterns found. ✅ Clear.
- **Content-type spoofing:** `GetDocumentContentAsync` hardcodes `"application/pdf"` regardless of stored blob metadata — spoofing not possible via crafted IDs. ✅ Clear.

# Mouse UI fixes

Date: 2026-06-28
Owner: Mouse

## Navigation tree gap

Playwright computed-style inspection showed the drawer content is a column flex container and the `MudDivider` between the nav links and tree had `flex: 1 0 auto` / `flex-grow: 1`. When the tree content is shorter than the remaining drawer height, that divider consumes the spare height and pushes the `MudTreeView` down. The divider now has global `nav-tree-divider` styling in `app.css` that forces `flex: 0 0 auto`, keeping it as a 1px separator so the tree starts immediately beneath it.

## Cache badge refresh

Opening a PDF online caches it through `DocumentApiClient.GetPdfAsync` → `OfflineJsInterop.FetchAndCachePdfAsync`, but no app state event was raised after the cache write. `OfflineStateService` now exposes `DocumentCacheChanged` / `NotifyDocumentCacheChanged()`. `DocumentApiClient` raises it after a new network PDF cache write, `SyncService` raises it for successful sync cache writes, and `CacheStatus` raises it after clearing the cache. `NavMenu` and `CacheStatus` subscribe and refresh cached document IDs reactively.

/**
 * offline.js — ES module imported via IJSRuntime for Cache Storage operations.
 *
 * Cache layout (shared with service-worker.published.js):
 *   docviewer-api-v1  → /api/collections  (JSON)
 *                     → /api/documents/{id}/content  (PDF bytes)
 */

const API_CACHE = 'docviewer-api-v1';

// ---------------------------------------------------------------------------
// Collections
// ---------------------------------------------------------------------------

/** Returns the cached collections array, or null if not cached. */
export async function getCollections() {
    try {
        const cache = await caches.open(API_CACHE);
        const response = await cache.match('/api/collections');
        if (!response) return null;
        return await response.json();
    } catch {
        return null;
    }
}

/** Stores a collections array in Cache Storage. */
export async function cacheCollections(collections) {
    try {
        const cache = await caches.open(API_CACHE);
        const body = JSON.stringify(collections);
        const response = new Response(body, {
            headers: { 'Content-Type': 'application/json' }
        });
        await cache.put('/api/collections', response);
    } catch (e) {
        console.warn('[offline.js] Failed to cache collections:', e);
    }
}

// ---------------------------------------------------------------------------
// PDF documents
// ---------------------------------------------------------------------------

/**
 * Returns a blob object URL from cache, or null if not cached.
 * Use this for forced-offline mode.
 */
export async function tryGetPdf(docId) {
    try {
        const cache = await caches.open(API_CACHE);
        const response = await cache.match(`/api/documents/${docId}/content`);
        if (!response) return null;
        const blob = await response.blob();
        return URL.createObjectURL(blob);
    } catch {
        return null;
    }
}

/**
 * Cache-first PDF fetch.
 * Returns { objectUrl: string, fromCache: bool } or null on error.
 *
 * On cache hit  → creates blob URL from cached bytes.
 * On cache miss → fetches /api/documents/{id}/content, stores in cache,
 *                 then creates blob URL.
 */
export async function fetchAndCachePdf(docId) {
    const url = `/api/documents/${docId}/content`;
    try {
        const cache = await caches.open(API_CACHE);

        // Try cache first.
        const cached = await cache.match(url);
        if (cached) {
            const blob = await cached.blob();
            return { objectUrl: URL.createObjectURL(blob), fromCache: true };
        }

        // Fetch from network.
        const response = await fetch(url);
        if (!response.ok) return null;

        // Cache a clone; consume the original for blob URL.
        await cache.put(url, response.clone());
        const blob = await response.blob();
        return { objectUrl: URL.createObjectURL(blob), fromCache: false };
    } catch (e) {
        console.error('[offline.js] Failed to fetch/cache PDF:', e);
        return null;
    }
}

/**
 * Ensures a document's PDF is in Cache Storage for offline use, without
 * creating a blob URL. Skips the network fetch when already cached.
 * Returns true on success (newly cached or already present), false on failure.
 *
 * Used by the "Sync All" flow to pre-cache the entire library.
 */
export async function cachePdf(docId) {
    const url = `/api/documents/${docId}/content`;
    try {
        const cache = await caches.open(API_CACHE);

        // Already cached — nothing to do.
        const cached = await cache.match(url);
        if (cached) return true;

        const response = await fetch(url);
        if (!response.ok) return false;

        await cache.put(url, response);
        return true;
    } catch (e) {
        console.error('[offline.js] Failed to cache PDF:', e);
        return false;
    }
}

/**
 * Lists document IDs currently stored as PDF responses in Cache Storage.
 * Used by the UI to show which documents are actually available offline.
 */
export async function listCachedDocumentIds() {
    try {
        const cache = await caches.open(API_CACHE);
        const requests = await cache.keys();
        const ids = new Set();

        for (const request of requests) {
            const path = new URL(request.url, window.location.origin).pathname;
            const match = path.match(/^\/api\/documents\/([^/]+)\/content$/);
            if (match) ids.add(decodeURIComponent(match[1]));
        }

        return [...ids].sort();
    } catch (e) {
        console.warn('[offline.js] Failed to list cached PDFs:', e);
        return [];
    }
}

/**
 * Removes only cached PDF responses from Cache Storage.
 * Keeps /api/collections so the offline catalog remains available.
 */
export async function clearDocumentCache() {
    try {
        const cache = await caches.open(API_CACHE);
        const requests = await cache.keys();
        let cleared = 0;

        for (const request of requests) {
            const path = new URL(request.url, window.location.origin).pathname;
            if (!/^\/api\/documents\/[^/]+\/content$/.test(path)) continue;

            if (await cache.delete(request)) cleared++;
        }

        return cleared;
    } catch (e) {
        console.warn('[offline.js] Failed to clear cached PDFs:', e);
        return 0;
    }
}

/** Revokes a blob object URL to free memory. */
export function revokeObjectUrl(url) {
    if (url) URL.revokeObjectURL(url);
}

// ---------------------------------------------------------------------------
// Network status
// ---------------------------------------------------------------------------

export function isOnline() {
    return navigator.onLine;
}

/**
 * Registers online/offline event listeners that call back into Blazor.
 * dotNetRef must expose [JSInvokable] OnNavigatorOnline and OnNavigatorOffline.
 */
export function registerOnlineStatus(dotNetRef) {
    window.addEventListener('online',  () => dotNetRef.invokeMethodAsync('OnNavigatorOnline'));
    window.addEventListener('offline', () => dotNetRef.invokeMethodAsync('OnNavigatorOffline'));
}

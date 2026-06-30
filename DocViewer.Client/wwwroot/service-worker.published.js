// Caution! Be sure you understand the caveats before publishing an application with
// offline support. See https://aka.ms/blazor-offline-considerations

self.importScripts('./service-worker-assets.js');
self.addEventListener('install', event => event.waitUntil(onInstall(event)));
self.addEventListener('activate', event => event.waitUntil(onActivate(event)));
self.addEventListener('fetch', event => event.respondWith(onFetch(event)));

const cacheNamePrefix = 'offline-cache-';
const cacheName = `${cacheNamePrefix}${self.assetsManifest.version}`;
const apiCacheName = 'docviewer-api-v1'; // shared with offline.js

const offlineAssetsInclude = [ /\.dll$/, /\.pdb$/, /\.wasm/, /\.html/, /\.js$/, /\.json$/, /\.css$/, /\.woff$/, /\.png$/, /\.jpe?g$/, /\.gif$/, /\.ico$/, /\.blat$/, /\.dat$/, /\.webmanifest$/ ];
const offlineAssetsExclude = [ /^service-worker\.js$/ ];

// Replace with your base path if you are hosting on a subfolder. Ensure there is a trailing '/'.
const base = "/";
const baseUrl = new URL(base, self.origin);
const manifestUrlList = self.assetsManifest.assets.map(asset => new URL(asset.url, baseUrl).href);

async function onInstall(event) {
    console.info('Service worker: Install');

    // Fetch and cache all matching items from the assets manifest
    const assetsRequests = self.assetsManifest.assets
        .filter(asset => offlineAssetsInclude.some(pattern => pattern.test(asset.url)))
        .filter(asset => !offlineAssetsExclude.some(pattern => pattern.test(asset.url)))
        .map(asset => new Request(asset.url, { integrity: asset.hash, cache: 'no-cache' }));
    await caches.open(cacheName).then(cache => cache.addAll(assetsRequests));

    // Activate this updated worker immediately instead of waiting for all tabs to
    // close. Without this, the old worker keeps serving a stale app shell whose
    // fingerprinted assets no longer exist, leaving the page stuck at the loader.
    await self.skipWaiting();
}

async function onActivate(event) {
    console.info('Service worker: Activate');

    // Take control of open pages right away so the fresh shell is served on reload.
    await self.clients.claim();

    // Delete unused app-shell caches (keep apiCacheName — it is managed separately).
    const cacheKeys = await caches.keys();
    await Promise.all(cacheKeys
        .filter(key => key.startsWith(cacheNamePrefix) && key !== cacheName)
        .map(key => caches.delete(key)));
}

async function onFetch(event) {
    if (event.request.method !== 'GET') return fetch(event.request);

    const url = new URL(event.request.url);
    const path = url.pathname;

    // Network-first for /api/collections — always try to get fresh data; fall back to cache.
    if (path === '/api/collections') {
        return networkFirst(event.request, apiCacheName);
    }

    // Cache-first for PDF content — PDFs are large; serve from cache when available.
    if (path.startsWith('/api/documents/') && path.endsWith('/content')) {
        return cacheFirst(event.request, apiCacheName);
    }

    // App shell: cache-first; serve index.html for SPA navigation misses.
    const appCache = await caches.open(cacheName);
    const shouldServeIndexHtml = event.request.mode === 'navigate'
        && !manifestUrlList.some(u => u === event.request.url);
    const request = shouldServeIndexHtml ? 'index.html' : event.request;
    const cachedResponse = await appCache.match(request);
    return cachedResponse || fetch(event.request);
}

/** Network-first: try network, update cache, fall back to cache on failure. */
async function networkFirst(request, cacheName) {
    const cache = await caches.open(cacheName);
    try {
        const response = await fetch(request);
        if (response.ok) await cache.put(request, response.clone());
        return response;
    } catch {
        const cached = await cache.match(request);
        return cached || new Response(JSON.stringify({ error: 'offline' }), {
            status: 503,
            headers: { 'Content-Type': 'application/json' }
        });
    }
}

/** Cache-first: return cached if present; otherwise fetch, cache, and return. */
async function cacheFirst(request, cacheName) {
    const cache = await caches.open(cacheName);
    const cached = await cache.match(request);
    if (cached) return cached;
    try {
        const response = await fetch(request);
        if (response.ok) await cache.put(request, response.clone());
        return response;
    } catch {
        return new Response('', { status: 503 });
    }
}

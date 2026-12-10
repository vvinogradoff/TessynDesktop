// Minimal app-shell service worker: caches hashed assets (cache-first) and index.html (network-first).
// Never touches /api/*, /link/* or /go (the open-in-browser hop must reach the server untouched).
const CACHE = 'tessyn-shell-v1';
const SHELL = ['/', '/index.html'];

self.addEventListener('install', (event) => {
	event.waitUntil(caches.open(CACHE).then((c) => c.addAll(SHELL)).then(() => self.skipWaiting()));
});

self.addEventListener('activate', (event) => {
	event.waitUntil(
		caches.keys().then((keys) => Promise.all(keys.filter((k) => k !== CACHE).map((k) => caches.delete(k)))).then(() => self.clients.claim()),
	);
});

// ---- Web Push -----------------------------------------------------------------------------------------------
// The server sends { title, body, tag, data: { nodeId, itemId } }. Every push must show a notification (userVisibleOnly), so a payload
// that cannot be read still shows a generic one. The Home Screen badge is the number of notifications still showing.
function updateBadge() {
	return self.registration.getNotifications().then((shown) => {
		const nav = self.navigator;
		if (!nav) return undefined;
		if (shown.length === 0) return nav.clearAppBadge ? nav.clearAppBadge() : undefined;
		return nav.setAppBadge ? nav.setAppBadge(shown.length) : undefined;
	}).catch(() => {});
}

self.addEventListener('push', (event) => {
	let payload = {};
	try { payload = event.data ? event.data.json() : {}; } catch (e) { payload = {}; }
	const data = payload.data || {};
	event.waitUntil(
		self.registration.showNotification(payload.title || 'Tessyn', {
			body: payload.body || '',
			tag: payload.tag || undefined,
			icon: '/icon-192.png',
			data,
		}).then(updateBadge),
	);
});

// A tap: focus an open window and tell it which session to show on its Focus tab, or start the app on that session.
self.addEventListener('notificationclick', (event) => {
	event.notification.close();
	const nodeId = (event.notification.data || {}).nodeId;
	event.waitUntil((async () => {
		const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
		const open = windows.find((w) => 'focus' in w);
		if (open) {
			await open.focus();
			if (nodeId) open.postMessage({ type: 'tessyn-open-focus', nodeId });
		} else {
			await self.clients.openWindow(nodeId ? '/?focus=' + encodeURIComponent(nodeId) + '#/s/' + encodeURIComponent(nodeId) : '/');
		}
		await updateBadge();
	})());
});

self.addEventListener('fetch', (event) => {
	const req = event.request;
	if (req.method !== 'GET') return;
	const url = new URL(req.url);
	if (url.origin !== self.location.origin) return;
	if (url.pathname.startsWith('/api/') || url.pathname.startsWith('/link/') || url.pathname === '/healthz' || url.pathname === '/go') return;

	if (url.pathname.startsWith('/assets/')) {
		event.respondWith(
			caches.match(req).then((hit) => hit || fetch(req).then((res) => {
				if (res.ok) { const copy = res.clone(); caches.open(CACHE).then((c) => c.put(req, copy)); }
				return res;
			})),
		);
		return;
	}

	// index.html / navigations / manifest / icons: network first, fall back to cache when offline.
	event.respondWith(
		fetch(req).then((res) => {
			if (res.ok && (req.mode === 'navigate' || SHELL.includes(url.pathname))) {
				const copy = res.clone();
				caches.open(CACHE).then((c) => c.put(req.mode === 'navigate' ? '/index.html' : req, copy));
			}
			return res;
		}).catch(() => caches.match(req.mode === 'navigate' ? '/index.html' : req)),
	);
});

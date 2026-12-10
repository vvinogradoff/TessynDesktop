import { readJson, removeKey, writeJson } from './storage';

// "Open in browser": links to these hosts go through our own /go hop, so iOS keeps the navigation in the browser instead of
// handing it to the app that claims the domain through Universal Links (GitHub). Per device, in localStorage; no server state.

export type BrowserLinkStrategy = 'safari' | 'redirect' | 'page' | 'direct';

export interface BrowserLinkSettings {
	hosts: string[];
	strategy: BrowserLinkStrategy;
}

export const DEFAULT_HOSTS: readonly string[] = ['github.com', '*.github.com'];
export const DEFAULT_STRATEGY: BrowserLinkStrategy = 'safari';
export const STRATEGIES: { id: BrowserLinkStrategy; label: string; hint: string }[] = [
	{ id: 'safari', label: 'Always Safari', hint: 'On iPhone and iPad the link becomes x-safari-https://, which opens in Safari and never in an app (iOS 17+; default). Elsewhere the link opens as it is.' },
	{ id: 'redirect', label: 'Server redirect', hint: 'Tessyn answers with a 302 to the link.' },
	{ id: 'page', label: 'Redirect page', hint: 'Tessyn shows a blank page that moves on at once (try this if the redirect still opens the app).' },
	{ id: 'direct', label: 'Direct (off)', hint: 'The link is opened as it is; the list is ignored.' },
];

// v2: the default method became 'safari'; a new key makes devices that stored the old default start from the new one.
const KEY = 'browserLinks.v2';
const SAFARI_PREFIX = 'x-safari-';
const GO_PATH = '/go';

export function defaultSettings(): BrowserLinkSettings {
	return { hosts: [...DEFAULT_HOSTS], strategy: DEFAULT_STRATEGY };
}

/** Lower-cased host pattern ("github.com" or "*.github.com"), or undefined when the text is not one. Accepts a pasted URL. */
export function normalizeHostPattern(text: string): string | undefined {
	let t = text.trim().toLowerCase();
	if (!t) return undefined;
	t = t.replace(/^[a-z][a-z0-9+.-]*:\/\//, '').replace(/[/?#].*$/, '');
	const wild = t.startsWith('*.');
	const host = wild ? t.slice(2) : t;
	if (!/^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$/.test(host)) return undefined;
	return wild ? `*.${host}` : host;
}

/** Exact host, or `*.domain` (any subdomain of domain, not the bare domain). */
export function hostMatches(host: string, patterns: readonly string[]): boolean {
	const h = host.toLowerCase().replace(/\.$/, '');
	return patterns.some((p) => (p.startsWith('*.') ? h.endsWith(p.slice(1)) && h.length > p.length - 1 : h === p));
}

export function loadBrowserLinks(): BrowserLinkSettings {
	const raw = readJson<Partial<BrowserLinkSettings> | null>(KEY, null);
	if (!raw || typeof raw !== 'object') return defaultSettings();
	const hosts = Array.isArray(raw.hosts) ? raw.hosts.map((h) => (typeof h === 'string' ? normalizeHostPattern(h) : undefined)).filter((h): h is string => !!h) : [...DEFAULT_HOSTS];
	const strategy = STRATEGIES.some((s) => s.id === raw.strategy) ? (raw.strategy as BrowserLinkStrategy) : DEFAULT_STRATEGY;
	return { hosts, strategy };
}

export function saveBrowserLinks(s: BrowserLinkSettings): void {
	writeJson(KEY, s);
}

export function resetBrowserLinks(): BrowserLinkSettings {
	removeKey(KEY);
	return defaultSettings();
}

/**
 * The href to put on an external link: the url itself, or (https url whose host is on the list) our /go hop.
 * Every external link surface goes through this one function.
 */
export function externalHref(url: string, settings: BrowserLinkSettings = loadBrowserLinks()): string {
	if (settings.strategy === 'direct') return url;
	let u: URL;
	try { u = new URL(url); } catch { return url; }
	if (u.protocol !== 'https:' || !hostMatches(u.hostname, settings.hosts)) return url;
	if (settings.strategy === 'safari') return isAppleMobile() ? SAFARI_PREFIX + url : url;
	const mode = settings.strategy === 'page' ? '&m=page' : '';
	return `${GO_PATH}?u=${encodeURIComponent(url)}${mode}`;
}

/** iPhone or iPad, including iPadOS that reports itself as a Mac with touch. */
export function isAppleMobile(nav: Pick<Navigator, 'userAgent' | 'maxTouchPoints'> = navigator): boolean {
	return /iPhone|iPad|iPod/.test(nav.userAgent) || (/Macintosh/.test(nav.userAgent) && nav.maxTouchPoints > 1);
}

/** Opens a link in a new window through the same rule (long-press on a tag chip). */
export function openExternal(url: string): void {
	window.open(externalHref(url), '_blank', 'noopener,noreferrer');
}

let installed = false;
/**
 * Markdown is rendered (and cached) as HTML strings, so its links are rewritten at tap time instead: on a click the
 * anchor's href is swapped for the /go hop before the browser navigates. Idempotent.
 */
export function installExternalLinkRewrite(): void {
	if (installed || typeof document === 'undefined') return;
	installed = true;
	const rewrite = (e: Event): void => {
		const a = e.target instanceof Element ? e.target.closest<HTMLAnchorElement>('a[href]') : null;
		if (!a || a.hasAttribute('download')) return;
		const href = a.getAttribute('href') ?? '';
		if (!/^https:\/\//i.test(href)) return;
		const next = externalHref(href);
		if (next !== href) a.setAttribute('href', next);
	};
	// pointerdown too: the iOS long-press menu reads the href while the finger is still down
	for (const type of ['pointerdown', 'click']) document.addEventListener(type, rewrite, true);
}

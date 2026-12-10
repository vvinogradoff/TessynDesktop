import { beforeEach, describe, expect, it, vi } from 'vitest';
import { defaultSettings, externalHref, hostMatches, loadBrowserLinks, normalizeHostPattern, saveBrowserLinks } from './browserLinks';

describe('hostMatches', () => {
	it('matches exact hosts and wildcard subdomains only', () => {
		expect(hostMatches('github.com', ['github.com'])).toBe(true);
		expect(hostMatches('GitHub.com', ['github.com'])).toBe(true);
		expect(hostMatches('www.github.com', ['github.com'])).toBe(false);
		expect(hostMatches('www.github.com', ['*.github.com'])).toBe(true);
		expect(hostMatches('github.com', ['*.github.com'])).toBe(false);
		expect(hostMatches('evilgithub.com', ['*.github.com', 'github.com'])).toBe(false);
		expect(hostMatches('github.com.evil.io', ['github.com'])).toBe(false);
	});
});

describe('normalizeHostPattern', () => {
	it('accepts hosts, wildcards and pasted urls; rejects junk', () => {
		expect(normalizeHostPattern(' GitHub.com ')).toBe('github.com');
		expect(normalizeHostPattern('*.github.com')).toBe('*.github.com');
		expect(normalizeHostPattern('https://github.com/o/r?x=1')).toBe('github.com');
		expect(normalizeHostPattern('localhost')).toBeUndefined();
		expect(normalizeHostPattern('a b.com')).toBeUndefined();
		expect(normalizeHostPattern('')).toBeUndefined();
	});
});

describe('externalHref', () => {
	const s = { ...defaultSettings(), strategy: 'redirect' as const };
	it('routes listed https hosts through /go and leaves the rest', () => {
		expect(externalHref('https://github.com/o/r/pull/1?a=1&b=2', s)).toBe('/go?u=' + encodeURIComponent('https://github.com/o/r/pull/1?a=1&b=2'));
		expect(externalHref('https://example.org/x', s)).toBe('https://example.org/x');
		expect(externalHref('http://github.com/x', s)).toBe('http://github.com/x');
		expect(externalHref('not a url', s)).toBe('not a url');
	});
	it('page strategy adds the mode; direct leaves everything', () => {
		expect(externalHref('https://github.com/x', { ...s, strategy: 'page' })).toMatch(/&m=page$/);
		expect(externalHref('https://github.com/x', { ...s, strategy: 'direct' })).toBe('https://github.com/x');
	});
});

describe('storage', () => {
	beforeEach(() => {
		const m = new Map<string, string>();
		vi.stubGlobal('localStorage', { getItem: (k: string) => m.get(k) ?? null, setItem: (k: string, v: string) => void m.set(k, v), removeItem: (k: string) => void m.delete(k) });
	});
	it('defaults, round-trips and tolerates garbage', () => {
		expect(loadBrowserLinks()).toEqual(defaultSettings());
		saveBrowserLinks({ hosts: ['example.org'], strategy: 'page' });
		expect(loadBrowserLinks()).toEqual({ hosts: ['example.org'], strategy: 'page' });
		localStorage.setItem('tessyn.browserLinks.v2', '{"hosts":[1,"bad host","x.io"],"strategy":"zzz"}');
		expect(loadBrowserLinks()).toEqual({ hosts: ['x.io'], strategy: 'safari' });
	});
});

import { isAppleMobile } from './browserLinks';
describe('Always Safari', () => {
	const iphone = { userAgent: 'Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X)', maxTouchPoints: 5 };
	const ipad = { userAgent: 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7)', maxTouchPoints: 5 };
	const mac = { userAgent: 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7)', maxTouchPoints: 0 };
	const win = { userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64)', maxTouchPoints: 0 };
	it('recognises iPhone and iPadOS, not desktops', () => {
		expect(isAppleMobile(iphone)).toBe(true);
		expect(isAppleMobile(ipad)).toBe(true);
		expect(isAppleMobile(mac)).toBe(false);
		expect(isAppleMobile(win)).toBe(false);
	});
	it('is the default strategy', () => expect(defaultSettings().strategy).toBe('safari'));
});

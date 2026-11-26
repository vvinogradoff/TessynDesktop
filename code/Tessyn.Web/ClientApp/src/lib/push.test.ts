import { describe, expect, it } from 'vitest';
import { canTogglePush, derivePushState, focusParam, isOpenFocusMessage, notificationTarget, pushMenuLabel, urlBase64ToBytes } from './push';
import type { PushEnv } from './push';

const capable: PushEnv = {
	hasServiceWorker: true, hasPushManager: true, hasNotification: true, standalone: true, isIos: true, permission: 'default', subscribed: false,
};

describe('derivePushState', () => {
	it('is off for a capable, installed app that has not asked yet', () => {
		expect(derivePushState(capable)).toBe('off');
	});

	it('is on only with a granted permission and a live subscription', () => {
		expect(derivePushState({ ...capable, permission: 'granted', subscribed: true })).toBe('on');
		expect(derivePushState({ ...capable, permission: 'granted', subscribed: false })).toBe('off');
		expect(derivePushState({ ...capable, permission: 'default', subscribed: true })).toBe('off');
	});

	it('is blocked when the permission was denied', () => {
		expect(derivePushState({ ...capable, permission: 'denied', subscribed: true })).toBe('blocked');
	});

	it('asks an iPhone tab in Safari to be added to the Home Screen, whatever the engine exposes', () => {
		expect(derivePushState({ ...capable, standalone: false })).toBe('needs-install');
		expect(derivePushState({ ...capable, standalone: false, hasPushManager: false, hasNotification: false })).toBe('needs-install');
	});

	it('is unsupported outside iOS without the APIs, installed or not', () => {
		expect(derivePushState({ ...capable, isIos: false, hasPushManager: false })).toBe('unsupported');
		expect(derivePushState({ ...capable, isIos: false, hasServiceWorker: false })).toBe('unsupported');
		expect(derivePushState({ ...capable, isIos: false, standalone: false, hasNotification: false })).toBe('unsupported');
	});

	it('treats a desktop browser tab with the APIs as capable', () => {
		expect(derivePushState({ ...capable, isIos: false, standalone: false })).toBe('off');
	});

	it('is unsupported on iOS Home Screen without the APIs (old iOS)', () => {
		expect(derivePushState({ ...capable, hasPushManager: false })).toBe('unsupported');
	});
});

describe('menu', () => {
	it('labels every state and toggles only on and off', () => {
		expect(pushMenuLabel('on')).toBe('Notifications: on');
		expect(pushMenuLabel('off')).toBe('Notifications: off');
		expect(pushMenuLabel('blocked')).toContain('blocked');
		expect(pushMenuLabel('needs-install')).toContain('Home Screen');
		expect(pushMenuLabel('unsupported')).toContain('not supported');
		expect(['on', 'off', 'blocked', 'needs-install', 'unsupported'].filter((s) => canTogglePush(s as never))).toEqual(['on', 'off']);
	});
});

describe('urlBase64ToBytes', () => {
	it('decodes URL-safe base64 without padding', () => {
		// 0xfb 0xff 0xbe is "-_--" in URL-safe base64 ("+/++" in standard).
		expect(Array.from(urlBase64ToBytes('-_--'))).toEqual([0xfb, 0xff, 0xbe]);
		expect(Array.from(urlBase64ToBytes('AQI'))).toEqual([1, 2]);
		expect(urlBase64ToBytes('').length).toBe(0);
	});
});

describe('notification targets', () => {
	it('opens the session with a focus marker, or the app when no session is named', () => {
		expect(notificationTarget('n 1')).toBe('/?focus=n%201#/s/n%201');
		expect(notificationTarget(undefined)).toBe('/');
		expect(notificationTarget('')).toBe('/');
	});

	it('reads the focus query', () => {
		expect(focusParam('?focus=abc')).toBe('abc');
		expect(focusParam('?focus=a%20b')).toBe('a b');
		expect(focusParam('')).toBeNull();
		expect(focusParam('?focus=')).toBeNull();
	});

	it('recognises only the service worker message', () => {
		expect(isOpenFocusMessage({ type: 'tessyn-open-focus', nodeId: 'n1' })).toBe(true);
		expect(isOpenFocusMessage({ type: 'tessyn-open-focus', nodeId: '' })).toBe(false);
		expect(isOpenFocusMessage({ type: 'other', nodeId: 'n1' })).toBe(false);
		expect(isOpenFocusMessage(null)).toBe(false);
		expect(isOpenFocusMessage('tessyn-open-focus')).toBe(false);
	});
});

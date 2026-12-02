/** Web Push state logic (no browser calls here, so it is unit-testable). */

export type PushState = 'unsupported' | 'needs-install' | 'blocked' | 'off' | 'on';

/** What the browser reports about push; filled by readPushEnv() in api/push.ts. */
export interface PushEnv {
	hasServiceWorker: boolean;
	hasPushManager: boolean;
	hasNotification: boolean;
	/** Running as an installed Home Screen app (display-mode standalone / navigator.standalone). */
	standalone: boolean;
	isIos: boolean;
	permission: 'default' | 'granted' | 'denied';
	/** A push subscription exists in this browser. */
	subscribed: boolean;
}

/**
 * iOS only exposes push to a Home Screen app, so a tab in Safari is "not installed" however capable the engine is; any other browser
 * without the APIs is "unsupported". Then the permission decides: denied is blocked (only the OS settings can undo it), and a granted
 * permission with a live subscription is on.
 */
export function derivePushState(env: PushEnv): PushState {
	if (env.isIos && !env.standalone) return 'needs-install';
	if (!env.hasServiceWorker || !env.hasPushManager || !env.hasNotification) return 'unsupported';
	if (env.permission === 'denied') return 'blocked';
	return env.permission === 'granted' && env.subscribed ? 'on' : 'off';
}

/** The menu line for each state. */
export function pushMenuLabel(state: PushState): string {
	switch (state) {
		case 'on': return 'Notifications: on';
		case 'off': return 'Notifications: off';
		case 'blocked': return 'Notifications: blocked in Settings';
		case 'needs-install': return 'Notifications: add to Home Screen first';
		case 'unsupported': return 'Notifications: not supported';
	}
}

/** Only on and off can be toggled by a tap. */
export function canTogglePush(state: PushState): boolean {
	return state === 'on' || state === 'off';
}

/** The public VAPID key (URL-safe base64) as the bytes pushManager.subscribe wants. */
export function urlBase64ToBytes(value: string): Uint8Array<ArrayBuffer> {
	const padded = value + '='.repeat((4 - (value.length % 4)) % 4);
	const raw = atob(padded.replace(/-/g, '+').replace(/_/g, '/'));
	const bytes = new Uint8Array(new ArrayBuffer(raw.length));
	for (let i = 0; i < raw.length; i++) bytes[i] = raw.charCodeAt(i);
	return bytes;
}

/** The app-relative URL a notification click opens: the session, and `focus` says to land on its Focus tab. */
export function notificationTarget(nodeId: string | undefined | null): string {
	return nodeId ? `/?focus=${encodeURIComponent(nodeId)}#/s/${encodeURIComponent(nodeId)}` : '/';
}

/** The nodeId named by a `?focus=` query of the start URL (a notification opened the app cold), or null. */
export function focusParam(search: string): string | null {
	return new URLSearchParams(search).get('focus') || null;
}

/** The message the service worker posts to an open window when a notification is clicked. */
export const OPEN_FOCUS_MESSAGE = 'tessyn-open-focus';

export interface OpenFocusMessage { type: typeof OPEN_FOCUS_MESSAGE; nodeId: string }

export function isOpenFocusMessage(data: unknown): data is OpenFocusMessage {
	if (typeof data !== 'object' || data === null) return false;
	const m = data as { type?: unknown; nodeId?: unknown };
	return m.type === OPEN_FOCUS_MESSAGE && typeof m.nodeId === 'string' && m.nodeId.length > 0;
}

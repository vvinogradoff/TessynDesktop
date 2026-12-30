import { isStandalone } from '../lib/platform';
import { derivePushState, urlBase64ToBytes } from '../lib/push';
import type { PushEnv, PushState } from '../lib/push';
import { CLIENT_HEADERS } from './http';

/** What the Notifications menu item talks to; the mock build swaps it so the flows run without a push service. */
export interface PushBackend {
	read(): Promise<PushState>;
	/** Must be called straight from the tap handler: iOS only shows the permission prompt inside a user gesture. */
	enable(): Promise<PushState>;
	disable(): Promise<PushState>;
	/** Sends a subscription this browser already has to the server again: the server forgets it at sign-out. Asks for nothing. */
	resend(): Promise<void>;
}

export class PushError extends Error {}

async function currentRegistration(): Promise<ServiceWorkerRegistration | undefined> {
	if (!('serviceWorker' in navigator)) return undefined;
	try { return await navigator.serviceWorker.getRegistration(); } catch { return undefined; }
}

async function readEnv(): Promise<PushEnv> {
	const registration = await currentRegistration();
	const subscription = registration ? await registration.pushManager.getSubscription().catch(() => null) : null;
	return {
		hasServiceWorker: 'serviceWorker' in navigator,
		hasPushManager: 'PushManager' in window,
		hasNotification: 'Notification' in window,
		standalone: isStandalone(),
		isIos: /iPad|iPhone|iPod/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1),
		permission: 'Notification' in window ? Notification.permission : 'default',
		subscribed: subscription !== null,
	};
}

async function post(path: string, body: unknown): Promise<void> {
	const res = await fetch(path, {
		method: 'POST',
		credentials: 'same-origin',
		headers: { 'Content-Type': 'application/json', ...CLIENT_HEADERS },
		body: JSON.stringify(body),
	});
	if (!res.ok) throw new PushError(`The server refused the subscription (${res.status})`);
}

async function enable(): Promise<PushState> {
	// First await of the handler: the permission prompt has to open inside the tap's user gesture.
	const permission = await Notification.requestPermission();
	if (permission !== 'granted') return derivePushState(await readEnv());

	const registration = await navigator.serviceWorker.ready;
	const keyResponse = await fetch('/api/push/key', { credentials: 'same-origin' });
	if (!keyResponse.ok) throw new PushError(`Could not read the push key (${keyResponse.status})`);
	const { publicKey } = (await keyResponse.json()) as { publicKey: string };

	const subscription = (await registration.pushManager.getSubscription())
		?? (await registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: urlBase64ToBytes(publicKey) }));
	await post('/api/push/subscribe', subscription.toJSON());
	return derivePushState(await readEnv());
}

async function disable(): Promise<PushState> {
	const registration = await currentRegistration();
	const subscription = registration ? await registration.pushManager.getSubscription() : null;
	if (subscription) {
		await post('/api/push/unsubscribe', { endpoint: subscription.endpoint });
		await subscription.unsubscribe();
	}
	return derivePushState(await readEnv());
}

async function resend(): Promise<void> {
	if (!('Notification' in globalThis) || Notification.permission !== 'granted') return;
	const registration = await currentRegistration();
	const subscription = registration ? await registration.pushManager.getSubscription() : null;
	if (subscription) await post('/api/push/subscribe', subscription.toJSON());
}

export const httpPushBackend: PushBackend = {
	read: async () => derivePushState(await readEnv()),
	enable,
	disable,
	resend,
};

let backend: PushBackend = httpPushBackend;
export function setPushBackend(next: PushBackend): void { backend = next; }
export function getPushBackend(): PushBackend { return backend; }

import { setTransport } from '../api/rpc';
import { setPushBackend } from '../api/push';
import type { PushState } from '../lib/push';
import { deliveryTiming } from '../api/delivery';
import { createMockTransport } from './daemon';

/** A push backend with no browser or server behind it: the Notifications menu item flips between off and on. */
function installMockPush(): void {
	let state: PushState = (new URLSearchParams(window.location.search).get('push') as PushState | null) ?? 'off';
	setPushBackend({
		read: async () => state,
		enable: async () => { state = 'on'; return state; },
		disable: async () => { state = 'off'; return state; },
		resend: async () => { if (state === 'on') sessionStorage.setItem(RESENT_KEY, String(resends() + 1)); },
	});
}

/** Counted in sessionStorage so that it survives the reload of an account switch. */
const RESENT_KEY = 'tessyn.mock.resent';
const resends = () => Number(sessionStorage.getItem(RESENT_KEY) ?? 0);

/** The flows start at the sign-in form; `?start` leaves the address alone, to look at the start page. */
function openAtSignIn(): void {
	const query = new URLSearchParams(window.location.search);
	if (window.location.hash !== '' || query.has('start') || query.has('signedin') || sessionStorage.getItem('tessyn.mock.auth') !== null) return;
	window.history.replaceState(null, '', window.location.pathname + window.location.search + '#/login');
}

/** Installs the mock transport and exposes a small test hook (window.__mock) for the Playwright flows. */
export function installMock(): void {
	openAtSignIn();
	const { transport, daemon, delivery, accounts } = createMockTransport();
	setTransport(transport);
	installMockPush();
	(window as unknown as { __mock: unknown }).__mock = {
		connectDesktop: () => accounts.connectDesktop(),
		decideElsewhere: (id: string) => accounts.decideElsewhere(id),
		demote: () => accounts.demote(),
		pushResends: resends,
		setOnline: (v: boolean) => daemon.setOnline(v),
		emit: (m: string, p?: unknown) => daemon.emit(m, p),
		liveId: () => daemon.liveId,
		addHeld: (nodeId: string, text: string) => daemon.addHeld(nodeId, text),
		compactSilently: (name: string) => daemon.compactSilently(name),
		failNextProfileSwitch: (message: string) => daemon.failNextProfileSwitch(message),
		// Delivery of mutating actions (the relay's two phases): hold a delivery at the desktop, show a retry, finish or fail it.
		deliveryHold: (on: boolean) => delivery.setHold(on),
		deliveryProgress: (state: 'accepted' | 'forwarding' | 'retrying', attempt: number) => delivery.progress(state, attempt),
		deliveryRelease: () => delivery.release(),
		deliveryFail: (message: string) => delivery.fail(message),
		deliveryDropEvents: (on: boolean) => delivery.setDropEvents(on),
		/** Makes the SPA ask the server after 300 ms instead of 15 s, so a lost event can be tested. */
		fastPoll: () => { deliveryTiming.pollFirstMs = 300; deliveryTiming.pollEveryMs = 300; },
	};
}

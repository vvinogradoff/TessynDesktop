import { setTransport } from '../api/rpc';
import { setPushBackend } from '../api/push';
import type { PushState } from '../lib/push';
import { createMockTransport } from './daemon';

/** A push backend with no browser or server behind it: the Notifications menu item flips between off and on. */
function installMockPush(): void {
	let state: PushState = (new URLSearchParams(window.location.search).get('push') as PushState | null) ?? 'off';
	setPushBackend({
		read: async () => state,
		enable: async () => { state = 'on'; return state; },
		disable: async () => { state = 'off'; return state; },
	});
}

/** Installs the mock transport and exposes a small test hook (window.__mock) for the Playwright flows. */
export function installMock(): void {
	const { transport, daemon } = createMockTransport();
	setTransport(transport);
	installMockPush();
	(window as unknown as { __mock: unknown }).__mock = {
		setOnline: (v: boolean) => daemon.setOnline(v),
		emit: (m: string, p?: unknown) => daemon.emit(m, p),
		liveId: () => daemon.liveId,
		compactSilently: (name: string) => daemon.compactSilently(name),
		failNextProfileSwitch: (message: string) => daemon.failNextProfileSwitch(message),
	};
}

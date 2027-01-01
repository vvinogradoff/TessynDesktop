import { parseRoute } from './routes';

/** Changes the hash route. `replace` leaves no history entry; listeners are told either way. */
export function navigate(hash: string, replace = false): void {
	const url = window.location.pathname + window.location.search + hash;
	if (replace) window.history.replaceState(null, '', url);
	else window.history.pushState(null, '', url);
	window.dispatchEvent(new HashChangeEvent('hashchange'));
}

let held: string | null = null;

/**
 * The token of a mailed link is a secret: it is taken out of the address bar (and the history) as soon as it is seen and only kept in memory.
 */
export function takeSetPasswordToken(): string | null {
	const route = parseRoute(window.location.hash);
	if (route.page !== 'setPassword' || !route.token) return held;
	held = route.token;
	window.history.replaceState(null, '', window.location.pathname + window.location.search + '#/set-password');
	return held;
}

export function dropSetPasswordToken(): void {
	held = null;
}

// The hash routes (contract section 9) and which screen each one shows, without browser calls, so both are unit-testable.

export type Route =
	| { page: 'home' | 'login' | 'register' | 'forgot' | 'privacy' | 'terms' | 'account' | 'admin' | 'connect' | 'session' }
	| { page: 'setPassword'; token?: string };

export type Screen = 'splash' | 'start' | 'app' | 'login' | 'register' | 'forgot' | 'setPassword' | 'privacy' | 'terms' | 'account' | 'admin' | 'connect';

const PLAIN = ['login', 'register', 'forgot', 'privacy', 'terms', 'account', 'admin', 'connect'] as const;
const SET_PASSWORD = '#/set-password';

export function parseRoute(hash: string): Route {
	if (hash.startsWith('#/s/') && hash.length > 4) return { page: 'session' };
	if (hash === SET_PASSWORD || hash.startsWith(SET_PASSWORD + '/')) {
		const token = hash.slice(SET_PASSWORD.length + 1);
		return token ? { page: 'setPassword', token } : { page: 'setPassword' };
	}
	const page = PLAIN.find((p) => hash === '#/' + p);
	return { page: page ?? 'home' };
}

export interface Visitor {
	auth: 'unknown' | 'in' | 'out';
	isAdmin: boolean;
	/** The installed app goes straight to sign in; the start page is for browsers. */
	standalone: boolean;
}

export function screenFor(route: Route, visitor: Visitor): Screen {
	const page = route.page;
	if (page === 'privacy' || page === 'terms' || page === 'setPassword') return page;
	if (visitor.auth === 'unknown') return 'splash';
	if (visitor.auth === 'out') {
		if (page === 'register' || page === 'forgot') return page;
		if (page === 'home') return visitor.standalone ? 'login' : 'start';
		// Any other route asks to sign in and stays in the address bar, so it opens afterwards.
		return 'login';
	}
	if (page === 'account' || page === 'connect') return page;
	if (page === 'admin') return visitor.isAdmin ? 'admin' : 'app';
	return 'app';
}

/** Where a fresh sign-in (or start) goes: null = stay on the route that was asked for. */
export function landingAfterSignIn(route: Route, hasLinkToken: boolean): string | null {
	if (route.page !== 'home' && route.page !== 'login') return null;
	if (!hasLinkToken) return '#/connect';
	return route.page === 'login' ? '' : null;
}

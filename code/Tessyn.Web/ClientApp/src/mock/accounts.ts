import type { AccountDetails, AccountResponse, AdminAccount, AdminChange, SiteInfo } from '../api/accounts';
import { ApiError } from '../api/rpc';
import type { Transport } from '../api/rpc';

// The account API of the mock build. Who signs in decides what is shown:
//   admin@example.test      the administrator, with accounts to decide on
//   new@example.test        approved, no link token yet
//   pending@example.test    not approved yet          suspended@example.test   suspended
//   anything else           an approved account with a linked desktop
// The password "wrong" is refused and "throttle" is throttled. In the address: ?registration=closed, ?operator=none, ?signedin=<email>.

const AUTH_KEY = 'tessyn.mock.auth';
const TOKEN_KEY = 'tessyn.mock.token.';
const LATENCY_MS = 60;

type AccountApi = Pick<Transport, 'login' | 'logout' | 'me' | 'site' | 'register' | 'forgot' | 'setPassword' | 'account' | 'createLinkToken' | 'deleteAccount' | 'adminAccounts' | 'adminChange'>;

const delay = <T,>(f: () => T): Promise<T> => new Promise((resolve, reject) => {
	window.setTimeout(() => { try { resolve(f()); } catch (e) { reject(e); } }, LATENCY_MS);
});

const refused = (status: number, code: string, message: string, retryAfter?: number) => new ApiError(status, code, message, retryAfter);
const throttled = (what = 'Too many attempts. Try again later.') => refused(429, 'throttled', what, 120);
/** Sign-in and account deletion count failures, and the server says so. */
const FAILED = 'Too many failed attempts';

const DAY = 24 * 3600_000;
const daysAgo = (n: number) => new Date(Date.now() - n * DAY).toISOString();

function seedAccounts(): AdminAccount[] {
	const make = (id: string, name: string, status: AdminAccount['status'], days: number, more: Partial<AdminAccount> = {}): AdminAccount => ({
		id, name, status, email: `${id}@example.test`, isAdmin: false, createdUtc: daysAgo(days), hasLinkToken: false, desktopOnline: false, ...more,
	});
	return [
		make('robin', 'Robin Waiting', 'pendingApproval', 0, { confirmedUtc: daysAgo(0) }),
		make('kim', 'Kim with a very long name that has to wrap on a narrow phone screen', 'pendingApproval', 1, { email: 'kim.with.a.very.long.address.indeed@subdomain.example.test' }),
		make('alex', 'Alex Unconfirmed', 'unconfirmed', 1),
		make('sam', 'Sam Approved', 'approved', 8, { lastSignInUtc: daysAgo(1), hasLinkToken: true, desktopOnline: true }),
		make('jo', 'Jo Suspended', 'suspended', 20, { lastSignInUtc: daysAgo(12), hasLinkToken: true }),
		make('max', 'Max Rejected', 'rejected', 25),
		make('admin', 'Ada Administrator', 'approved', 90, { isAdmin: true, lastSignInUtc: daysAgo(0), hasLinkToken: true, desktopOnline: true }),
	];
}

export interface MockAccounts {
	api: AccountApi;
	/** The desktop with the current link token connects. */
	connectDesktop(): void;
	/** Somebody else decides on this account in the meantime: the next change of it is a conflict. */
	decideElsewhere(id: string): void;
	/** The administrator who is signed in loses the flag. */
	demote(): void;
}

export function createMockAccounts(): MockAccounts {
	const query = new URLSearchParams(window.location.search);
	const accounts = seedAccounts();
	const conflicts = new Set<string>();
	let demoted = false;

	const seeded = query.get('signedin');
	if (seeded && sessionStorage.getItem(AUTH_KEY + '.seeded') === null) {
		sessionStorage.setItem(AUTH_KEY + '.seeded', '1');
		sessionStorage.setItem(AUTH_KEY, seeded);
	}

	const signedIn = () => sessionStorage.getItem(AUTH_KEY);
	// "made": a token was made and no desktop has used it yet; "linked": one has.
	const tokenState = (email: string): string => sessionStorage.getItem(TOKEN_KEY + email) ?? (email.startsWith('new@') ? 'none' : 'linked');
	const response = (email: string): AccountResponse => ({
		email, name: email === 'admin@example.test' ? 'Ada Administrator' : 'Vera Example', isAdmin: email === 'admin@example.test' && !demoted, hasLinkToken: tokenState(email) !== 'none',
	});
	const current = (): string => {
		const email = signedIn();
		if (!email) throw refused(401, '', 'Signed out');
		return email;
	};
	const requireAdmin = () => {
		if (!response(current()).isAdmin) throw refused(403, '', 'Not allowed');
	};

	const api: AccountApi = {
		login: (email, password) => delay(() => {
			if (password === 'throttle') throw throttled(FAILED);
			if (password === 'wrong' || !email) throw refused(401, 'invalidCredentials', 'Invalid email or password');
			if (email.startsWith('pending@')) throw refused(403, 'notApproved', "Your account isn't approved yet. You'll get an email when it is.");
			if (email.startsWith('suspended@')) throw refused(403, 'suspended', 'This account is suspended.');
			sessionStorage.setItem(AUTH_KEY, email);
			return response(email);
		}),
		logout: () => delay(() => { sessionStorage.removeItem(AUTH_KEY); }),
		me: () => delay(() => { const email = signedIn(); return email ? response(email) : null; }),
		site: () => delay<SiteInfo>(() => ({
			registrationOpen: query.get('registration') !== 'closed',
			publicUrl: 'https://tessyn.example.test',
			...(query.get('operator') === 'none' ? {} : { operatorName: 'Example Operator', contactEmail: 'help@example.test' }),
		})),
		register: (email, name) => delay(() => {
			if (query.get('registration') === 'closed') throw refused(403, 'registrationClosed', 'Registration is closed at the moment.');
			if (!name) throw refused(400, 'invalidName', 'Enter your name (up to 80 characters).');
			if (email.startsWith('throttled@')) throw throttled();
			if (email.startsWith('busy@')) throw refused(503, 'busy', "This isn't possible right now. Try again later.");
		}),
		forgot: (email) => delay(() => {
			if (email.startsWith('throttled@')) throw throttled();
		}),
		// The token's prefix picks the outcome: "expired…", "pending…", anything else is an approved account.
		setPassword: (token, password) => delay(() => {
			if (token.startsWith('expired')) throw refused(410, 'linkExpired', 'This link is no longer valid. Ask for a new one.');
			if (password.length < 12) throw refused(400, 'weakPassword', 'Use at least 12 characters, and not your email address.');
			return token.startsWith('pending') ? 'pending' : 'approved';
		}),
		account: () => delay<AccountDetails>(() => {
			const email = current();
			const state = tokenState(email);
			return { ...response(email), createdUtc: daysAgo(30), desktopOnline: state === 'linked', ...(state === 'none' ? {} : { linkTokenCreatedUtc: daysAgo(state === 'made' ? 0 : 7) }) };
		}),
		createLinkToken: () => delay(() => {
			sessionStorage.setItem(TOKEN_KEY + current(), 'made');
			return { token: 'mock-link-token-Zm9yIHRoZSBtb2NrIGJ1aWxkIG9ubHk', url: 'https://tessyn.example.test', createdUtc: new Date().toISOString() };
		}),
		deleteAccount: (password) => delay(() => {
			const account = response(current());
			if (password === 'throttle') throw throttled(FAILED);
			if (password === 'wrong') throw refused(401, 'invalidCredentials', 'Invalid email or password');
			if (account.isAdmin) throw refused(409, 'adminAccount', "The administrator's account can't be deleted.");
			sessionStorage.removeItem(AUTH_KEY);
		}),
		adminAccounts: () => delay(() => { requireAdmin(); return accounts.map((a) => ({ ...a })); }),
		adminChange: (id: string, change: AdminChange) => delay(() => {
			requireAdmin();
			const at = accounts.findIndex((a) => a.id === id);
			if (at < 0) throw refused(404, 'notFound', 'There is no such account.');
			if (conflicts.delete(id)) {
				accounts[at].status = 'rejected';
				throw refused(409, 'invalidState', 'This account has changed in the meantime. Reload the list.');
			}
			if (change === 'delete') { accounts.splice(at, 1); return; }
			accounts[at].status = change === 'approve' ? 'approved' : change === 'reject' ? 'rejected' : 'suspended';
			if (change === 'suspend') accounts[at].desktopOnline = false;
		}),
	};

	return {
		api,
		connectDesktop: () => { const email = signedIn(); if (email) sessionStorage.setItem(TOKEN_KEY + email, 'linked'); },
		decideElsewhere: (id) => { conflicts.add(id); },
		demote: () => { demoted = true; },
	};
}

import { afterEach, describe, expect, it, vi } from 'vitest';
import type { AdminAccount, AccountStatus } from '../api/accounts';
import { httpTransport } from '../api/http';
import { httpPushBackend } from '../api/push';
import { ApiError, RpcError, setUnauthorizedHandler } from '../api/rpc';
import { errorText } from '../components/site/errorText';
import { claimStorage, forgetStorage, OWNER_KEY } from './accountStorage';
import { adminActions, adminQuestion, splitAccounts } from './adminAccounts';
import { landingAfterSignIn, parseRoute, screenFor } from './routes';
import type { Visitor } from './routes';

class MemoryStorage implements Storage {
	private readonly map = new Map<string, string>();
	get length() { return this.map.size; }
	clear() { this.map.clear(); }
	getItem(key: string) { return this.map.get(key) ?? null; }
	key(index: number) { return [...this.map.keys()][index] ?? null; }
	removeItem(key: string) { this.map.delete(key); }
	setItem(key: string, value: string) { this.map.set(key, value); }
}

const out: Visitor = { auth: 'out', isAdmin: false, standalone: false };
const user: Visitor = { auth: 'in', isAdmin: false, standalone: false };
const admin: Visitor = { auth: 'in', isAdmin: true, standalone: false };
const screen = (hash: string, visitor: Visitor) => screenFor(parseRoute(hash), visitor);

describe('routes', () => {
	it('TC.WA.60 the start page is what a signed-out browser gets', () => {
		expect(screen('', out)).toBe('start');
		expect(screen('#/', out)).toBe('start');
		expect(screen('#/register', out)).toBe('register');
		expect(screen('#/forgot', out)).toBe('forgot');
		expect(screen('#/login', out)).toBe('login');
	});

	it('TC.WA.61 the set-password route carries the token, or nothing after it was taken out', () => {
		expect(parseRoute('#/set-password/ab_C-1')).toEqual({ page: 'setPassword', token: 'ab_C-1' });
		expect(parseRoute('#/set-password')).toEqual({ page: 'setPassword' });
		for (const visitor of [out, user, { ...out, auth: 'unknown' as const }]) expect(screen('#/set-password/x', visitor)).toBe('setPassword');
	});

	it('TC.WA.62 any other route asks to sign in first and is kept', () => {
		for (const hash of ['#/admin', '#/account', '#/connect', '#/s/abc']) {
			expect(screen(hash, out)).toBe('login');
			expect(landingAfterSignIn(parseRoute(hash), true)).toBeNull();
		}
		expect(screen('#/admin', admin)).toBe('admin');
		expect(screen('#/admin', user)).toBe('app');
		expect(screen('#/s/abc', user)).toBe('app');
		expect(landingAfterSignIn(parseRoute('#/login'), true)).toBe('');
	});

	it('TC.WA.63 without a link token a sign-in lands on "connect your desktop"', () => {
		expect(landingAfterSignIn(parseRoute('#/login'), false)).toBe('#/connect');
		expect(landingAfterSignIn(parseRoute(''), false)).toBe('#/connect');
		expect(landingAfterSignIn(parseRoute('#/admin'), false)).toBeNull();
	});

	it('TC.WA.68 the installed app goes straight to sign in', () => {
		expect(screen('', { ...out, standalone: true })).toBe('login');
	});

	it('TC.WA.69 privacy and terms are there signed in and out', () => {
		for (const visitor of [out, user, admin]) {
			expect(screen('#/privacy', visitor)).toBe('privacy');
			expect(screen('#/terms', visitor)).toBe('terms');
		}
	});
});

describe('account storage', () => {
	const filled = () => {
		const s = new MemoryStorage();
		claimStorage('Vera@Example.test', s);
		s.setItem('tessyn.draft.n1', 'half a message');
		s.setItem('tessyn.expanded', '{"a":true}');
		s.setItem('somethingElse', 'stays');
		return s;
	};

	it('TC.WA.66 another account removes everything of the previous one and asks for a reload', () => {
		const s = filled();
		expect(claimStorage('other@example.test', s)).toBe(true);
		expect(s.getItem('tessyn.draft.n1')).toBeNull();
		expect(s.getItem('tessyn.expanded')).toBeNull();
		expect(s.getItem(OWNER_KEY)).toBe('other@example.test');
		expect(s.getItem('somethingElse')).toBe('stays');
	});

	it('TC.WA.66 the same account keeps its settings, however the address is typed', () => {
		const s = filled();
		expect(claimStorage(' vera@example.TEST ', s)).toBe(false);
		expect(s.getItem('tessyn.draft.n1')).toBe('half a message');
	});

	it('TC.WA.66 data from before accounts is kept and claimed', () => {
		const s = new MemoryStorage();
		s.setItem('tessyn.expanded', '{}');
		expect(claimStorage('vera@example.test', s)).toBe(false);
		expect(s.getItem('tessyn.expanded')).toBe('{}');
	});

	it('TC.WA.66 a storage that refuses writes never causes a reload loop', () => {
		const s = filled();
		s.setItem = () => { throw new Error('quota'); };
		expect(claimStorage('other@example.test', s)).toBe(false);
	});

	it('TC.WA.64 deleting the account leaves nothing behind', () => {
		const s = filled();
		forgetStorage(s);
		expect(s.length).toBe(1);
	});
});

describe('administration', () => {
	const account = (status: AccountStatus, isAdmin = false): AdminAccount =>
		({ id: status, email: `${status}@example.test`, name: 'Pat', status, isAdmin, createdUtc: '2026-12-01T10:00:00Z', hasLinkToken: false, desktopOnline: false });
	const changes = (a: AdminAccount, own = false) => adminActions(a, own).map((x) => x.change);

	it('TC.WA.65 offers only the changes the server allows', () => {
		expect(changes(account('pendingApproval'))).toEqual(['approve', 'reject', 'delete']);
		expect(changes(account('approved'))).toEqual(['suspend', 'delete']);
		expect(changes(account('suspended'))).toEqual(['approve', 'delete']);
		expect(changes(account('rejected'))).toEqual(['approve', 'delete']);
		expect(changes(account('unconfirmed'))).toEqual(['delete']);
		expect(changes(account('approved', true), true)).toEqual([]);
		expect(changes(account('approved', true))).toEqual(['suspend']);
	});

	it('TC.WA.65 only somebody who was approved before is approved "again"', () => {
		const label = (status: Parameters<typeof account>[0]) => adminActions(account(status), false).find((a) => a.change === 'approve')?.label;
		expect([label('pendingApproval'), label('rejected'), label('suspended')]).toEqual(['Approve', 'Approve', 'Approve again']);
	});

	it('TC.WA.65 waiting first, and each question names the person', () => {
		const list = [account('approved'), account('pendingApproval')];
		expect(splitAccounts(list).waiting.map((a) => a.id)).toEqual(['pendingApproval']);
		for (const change of ['approve', 'reject', 'suspend', 'delete'] as const) expect(adminQuestion(change, list[0])).toContain('Pat (approved@example.test)');
	});
});

describe('account calls', () => {
	afterEach(() => { vi.unstubAllGlobals(); setUnauthorizedHandler(() => {}); });

	const answer = (status: number, body?: unknown, headers: Record<string, string> = {}) =>
		vi.fn(async (_path: string, _init?: RequestInit) => new Response(body === undefined ? null : JSON.stringify(body), { status, headers }));

	it('TC.WA.60 every POST carries the client header and a refusal keeps code, sentence and retry time', async () => {
		const fetch = answer(429, { error: 'Too many attempts. Try again later.', code: 'throttled' }, { 'Retry-After': '300' });
		vi.stubGlobal('fetch', fetch);
		const error = await httpTransport.register('a@example.test', 'Pat').then(() => null, (e: unknown) => e as ApiError);
		expect(error).toBeInstanceOf(ApiError);
		expect([error!.status, error!.code]).toEqual([429, 'throttled']);
		expect(errorText(error)).toBe('Too many attempts. Try again in 5 minutes.');
		for (const call of [() => httpTransport.forgot('a@example.test'), () => httpTransport.createLinkToken(), () => httpTransport.setPassword('t', 'p'),
			() => httpTransport.deleteAccount('p'), () => httpTransport.adminChange('id', 'approve'), () => httpTransport.login('a@example.test', 'p')]) await call().catch(() => {});
		for (const [, init] of fetch.mock.calls) {
			expect(init?.method).toBe('POST');
			expect((init?.headers as Record<string, string>)['X-Tessyn-Client']).toBe('web');
		}
	});

	it('TC.WA.62 a throttled call keeps the sentence of the server and says how long to wait', () => {
		expect(errorText(new ApiError(429, 'throttled', 'Too many failed attempts', 90))).toBe('Too many failed attempts. Try again in 90 seconds.');
		expect(errorText(new ApiError(429, 'throttled', 'Too many attempts. Try again later.', 120))).toBe('Too many attempts. Try again in 2 minutes.');
		expect(errorText(new ApiError(429, 'throttled', 'Too many attempts. Try again later.', 7199))).toBe('Too many attempts. Try again in 120 minutes.');
		expect(errorText(new ApiError(429, 'throttled', 'Too many attempts. Try again later.', 79_000))).toBe('Too many attempts. Try again in 22 hours.');
		expect(errorText(new ApiError(429, 'throttled', 'Too many failed attempts'))).toBe('Too many failed attempts');
	});

	it('TC.WA.65 a 403 without a body is a refusal, not a sign-out', async () => {
		const unauthorized = vi.fn();
		setUnauthorizedHandler(unauthorized);
		vi.stubGlobal('fetch', answer(403));
		const error = await httpTransport.adminAccounts().then(() => null, (e: unknown) => e as ApiError);
		expect([error?.status, error?.code]).toEqual([403, '']);
		expect(unauthorized).not.toHaveBeenCalled();
	});

	it('TC.WA.63 a busy desktop (-32003) is neither offline nor signed out', async () => {
		const unauthorized = vi.fn();
		setUnauthorizedHandler(unauthorized);
		vi.stubGlobal('fetch', answer(200, { error: { code: -32003, message: 'Too many requests at once' } }));
		const error = await httpTransport.rpc('tree.get', {}).then(() => null, (e: unknown) => e as RpcError);
		expect([error?.code, error?.message]).toEqual([-32003, 'Too many requests at once']);
		expect(unauthorized).not.toHaveBeenCalled();
	});

	it('TC.WA.64 a 401 of a signed-in call signs out; a wrong password does not', async () => {
		const unauthorized = vi.fn();
		setUnauthorizedHandler(unauthorized);
		vi.stubGlobal('fetch', answer(401, { error: 'Invalid email or password', code: 'invalidCredentials' }));
		await httpTransport.deleteAccount('nope').catch(() => {});
		await httpTransport.login('a@example.test', 'nope').catch(() => {});
		expect(unauthorized).not.toHaveBeenCalled();
		vi.stubGlobal('fetch', answer(401));
		await httpTransport.account().catch(() => {});
		await httpTransport.adminAccounts().catch(() => {});
		expect(unauthorized).toHaveBeenCalledTimes(2);
	});
});

describe('notification subscription', () => {
	afterEach(() => vi.unstubAllGlobals());

	async function resend(permission: string, subscription: unknown) {
		const fetch = vi.fn(async (_path: string, _init?: RequestInit) => new Response('{}'));
		vi.stubGlobal('fetch', fetch);
		vi.stubGlobal('Notification', { permission });
		vi.stubGlobal('navigator', { serviceWorker: { getRegistration: async () => ({ pushManager: { getSubscription: async () => subscription } }) } });
		await httpPushBackend.resend();
		return fetch;
	}
	const subscription = { toJSON: () => ({ endpoint: 'https://push.example.test/1' }) };

	it('TC.WA.67 an existing subscription is sent again', async () => {
		const fetch = await resend('granted', subscription);
		expect(fetch).toHaveBeenCalledTimes(1);
		expect(fetch.mock.calls[0][0]).toBe('/api/push/subscribe');
		expect(fetch.mock.calls[0][1]?.body).toContain('push.example.test');
	});

	it('TC.WA.67 nothing is sent without permission or subscription', async () => {
		expect(await resend('default', subscription)).not.toHaveBeenCalled();
		expect(await resend('granted', null)).not.toHaveBeenCalled();
	});
});

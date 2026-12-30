import { ApiError, newRequestId, notifyUnauthorized, RpcError, UploadError } from './rpc';
import type { Transport, EventSourceHandlers, EventSourceHandle, UploadHandle } from './rpc';
import type { RequestProgress } from '../lib/delivery';
import type { AccountDetails, AccountResponse, AdminAccount, LinkTokenResult, PasswordResult, SiteInfo } from './accounts';
import type { AttachmentResult, EventFrame } from './types';

interface RpcEnvelope { result?: unknown; error?: { code: number; message: string } }

const CODE_HTTP = -32603;
const CODE_OFFLINE = -32001;
/** POST attempts of one delivered action (the same request id each time) and the pause between them. */
const SUBMIT_TRIES = 3;
const SUBMIT_RETRY_MS = 1500;

/** CSRF defence: the server rejects every state-changing /api request without this header. Use it for ALL mutating fetches. */
export const CLIENT_HEADERS = { 'X-Tessyn-Client': 'web' } as const;

/** A call to the account API. `signedIn`: a 401 there means the sign-in has ended (a wrong password has its own code). */
async function call<T>(path: string, options: { body?: unknown; post?: boolean; signedIn?: boolean } = {}): Promise<T> {
	const post = options.post === true || options.body !== undefined;
	let res: Response;
	try {
		res = await fetch(path, {
			method: post ? 'POST' : 'GET',
			credentials: 'same-origin',
			headers: post ? { 'Content-Type': 'application/json', ...CLIENT_HEADERS } : {},
			body: options.body === undefined ? undefined : JSON.stringify(options.body),
		});
	} catch {
		throw new ApiError(0, 'network', 'Network error - check your connection');
	}
	if (res.ok) return (res.status === 204 ? undefined : await res.json()) as T;
	let body: { error?: string; code?: string } = {};
	try { body = (await res.json()) as typeof body; } catch { /* not JSON */ }
	const code = body.code ?? '';
	if (res.status === 401 && options.signedIn && code !== 'invalidCredentials') notifyUnauthorized();
	const retry = Number(res.headers.get('Retry-After'));
	throw new ApiError(res.status, code, body.error ?? `Server error (${res.status})`, Number.isFinite(retry) && retry > 0 ? retry : undefined);
}

export const httpTransport: Transport = {
	async rpc(method, params) {
		let res: Response;
		try {
			res = await fetch('/api/rpc', {
				method: 'POST',
				credentials: 'same-origin',
				headers: { 'Content-Type': 'application/json', ...CLIENT_HEADERS },
				body: JSON.stringify({ jsonrpc: '2.0', id: newRequestId(), method, params }),
			});
		} catch {
			throw new RpcError(CODE_OFFLINE, 'Network error - check your connection');
		}
		if (res.status === 401) {
			notifyUnauthorized();
			throw new RpcError(401, 'Logged out');
		}
		let body: RpcEnvelope | null = null;
		try { body = (await res.json()) as RpcEnvelope; } catch { /* not JSON */ }
		if (body?.error) throw new RpcError(body.error.code, body.error.message);
		if (!res.ok || !body) throw new RpcError(CODE_HTTP, `Server error (${res.status})`);
		return body.result;
	},

	async submit(method, params, requestId) {
		// The request id makes the call safe to repeat: a POST that failed on the network is sent again (the server delivers each id once).
		let lastError: unknown = null;
		for (let attempt = 0; attempt < SUBMIT_TRIES; attempt++) {
			if (attempt > 0) await new Promise((resolve) => setTimeout(resolve, SUBMIT_RETRY_MS));
			let res: Response;
			try {
				res = await fetch('/api/rpc', {
					method: 'POST',
					credentials: 'same-origin',
					headers: { 'Content-Type': 'application/json', ...CLIENT_HEADERS },
					body: JSON.stringify({ jsonrpc: '2.0', id: newRequestId(), method, params, requestId }),
				});
			} catch {
				lastError = new RpcError(CODE_OFFLINE, 'Network error - check your connection');
				continue;
			}
			if (res.status === 401) {
				notifyUnauthorized();
				throw new RpcError(401, 'Logged out');
			}
			let body: (RpcEnvelope & Partial<RequestProgress>) | null = null;
			try { body = (await res.json()) as RpcEnvelope & Partial<RequestProgress>; } catch { /* not JSON */ }
			if (body?.error && typeof body.state !== 'string') throw new RpcError(body.error.code, body.error.message);
			if (res.status === 202 && body && typeof body.requestId === 'string' && typeof body.state === 'string') return body as RequestProgress;
			throw new RpcError(CODE_HTTP, `Server error (${res.status})`);
		}
		throw lastError;
	},

	async requestStatus(requestId) {
		let res: Response;
		try {
			res = await fetch(`/api/requests/${encodeURIComponent(requestId)}`, { credentials: 'same-origin' });
		} catch {
			throw new RpcError(CODE_OFFLINE, 'Network error - check your connection');
		}
		if (res.status === 401) { notifyUnauthorized(); throw new RpcError(401, 'Logged out'); }
		if (res.status === 404) return null;
		if (!res.ok) throw new RpcError(CODE_HTTP, `Server error (${res.status})`);
		return (await res.json()) as RequestProgress;
	},

	login: (email, password) => call<AccountResponse>('/api/auth/login', { body: { email, password } }),

	async logout() {
		let res: Response;
		try {
			res = await fetch('/api/auth/logout', { method: 'POST', credentials: 'same-origin', headers: { ...CLIENT_HEADERS } });
		} catch {
			throw new Error('Network error - could not log out');
		}
		if (!res.ok) throw new Error(`Log out failed (${res.status})`);
	},

	async me() {
		const res = await fetch('/api/auth/me', { credentials: 'same-origin' });
		if (res.status === 401) return null;
		if (!res.ok) throw new Error(`me failed (${res.status})`);
		return (await res.json()) as AccountResponse;
	},

	site: () => call<SiteInfo>('/api/site'),
	register: (email, name) => call<void>('/api/auth/register', { body: { email, name } }),
	forgot: (email) => call<void>('/api/auth/forgot', { body: { email } }),
	setPassword: async (token, password) => (await call<{ status: PasswordResult }>('/api/auth/set-password', { body: { token, password } })).status,
	account: () => call<AccountDetails>('/api/account', { signedIn: true }),
	createLinkToken: () => call<LinkTokenResult>('/api/account/link-token', { post: true, signedIn: true }),
	deleteAccount: (password) => call<void>('/api/account/delete', { body: { password }, signedIn: true }),
	adminAccounts: async () => (await call<{ accounts: AdminAccount[] }>('/api/admin/accounts', { signedIn: true })).accounts,
	adminChange: async (id, change) => { await call(`/api/admin/accounts/${encodeURIComponent(id)}/${change}`, { post: true, signedIn: true }); },

	upload(nodeId, file, onProgress): UploadHandle {
		// XMLHttpRequest, not fetch: only XHR reports upload progress.
		const xhr = new XMLHttpRequest();
		const promise = new Promise<AttachmentResult>((resolve, reject) => {
			xhr.open('POST', '/api/attachments');
			xhr.withCredentials = true;
			for (const [k, v] of Object.entries(CLIENT_HEADERS)) xhr.setRequestHeader(k, v);
			xhr.responseType = 'text';
			xhr.upload.onprogress = (ev) => { if (ev.lengthComputable && ev.total > 0) onProgress(ev.loaded / ev.total); };
			xhr.onerror = () => reject(new UploadError(0, 'Network error - the upload did not finish'));
			xhr.onabort = () => reject(new UploadError(-1, 'Upload cancelled'));
			xhr.ontimeout = () => reject(new UploadError(0, 'The upload timed out'));
			xhr.onload = () => {
				if (xhr.status === 401) { notifyUnauthorized(); reject(new UploadError(401, 'Logged out')); return; }
				type UploadBody = Partial<AttachmentResult> & { error?: string };
				let body = null as UploadBody | null;
				try { body = JSON.parse(xhr.responseText) as UploadBody; } catch { /* not JSON */ }
				if (xhr.status >= 200 && xhr.status < 300 && body && typeof body.path === 'string') {
					onProgress(1);
					resolve(body as AttachmentResult);
				} else if (xhr.status === 413) reject(new UploadError(413, body?.error ?? 'The file is too large'));
				else reject(new UploadError(xhr.status, body?.error ?? `Upload failed (${xhr.status})`));
			};
			const form = new FormData();
			form.append('nodeId', nodeId);
			form.append('file', file, file.name);
			xhr.send(form);
		});
		return { promise, abort: () => xhr.abort() };
	},

	openEvents(handlers: EventSourceHandlers): EventSourceHandle {
		const es = new EventSource('/api/events', { withCredentials: true });
		es.onmessage = (ev: MessageEvent<string>) => {
			try { handlers.onFrame(JSON.parse(ev.data) as EventFrame); } catch { /* ignore malformed frame */ }
		};
		// The browser reconnects by itself (sending Last-Event-ID); we only report it.
		es.onerror = () => handlers.onError();
		return {
			close: () => es.close(),
			get closed() { return es.readyState === EventSource.CLOSED; },
		};
	},
};

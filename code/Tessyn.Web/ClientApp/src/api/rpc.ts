import type { RequestProgress } from '../lib/delivery';
import type { AccountDetails, AccountResponse, AdminAccount, AdminChange, LinkTokenResult, PasswordResult, SiteInfo } from './accounts';
import type { AttachmentResult, EventFrame } from './types';

export class RpcError extends Error {
	readonly code: number;
	constructor(code: number, message: string) {
		super(message);
		this.name = 'RpcError';
		this.code = code;
	}
}

/** An account call the server refused; `code` decides what the UI does, the message is the server's own sentence (status 0 = no network). */
export class ApiError extends Error {
	readonly status: number;
	readonly code: string;
	readonly retryAfterSeconds?: number;
	constructor(status: number, code: string, message: string, retryAfterSeconds?: number) {
		super(message);
		this.name = 'ApiError';
		this.status = status;
		this.code = code;
		this.retryAfterSeconds = retryAfterSeconds;
	}
}

/** Upload failure; `status` is the HTTP status (0 = network error, -1 = aborted by the user). */
export class UploadError extends Error {
	readonly status: number;
	constructor(status: number, message: string) {
		super(message);
		this.name = 'UploadError';
		this.status = status;
	}
}

export interface UploadHandle { promise: Promise<AttachmentResult>; abort(): void }

export interface EventSourceHandle { close(): void; readonly closed: boolean }
export interface EventSourceHandlers { onFrame(frame: EventFrame): void; onError(): void }

/** Everything the UI needs from the outside world; implemented by HTTP (production) or the mock daemon. */
export interface Transport {
	rpc(method: string, params: unknown): Promise<unknown>;
	/** A mutating call in two phases: the server answers at once with the progress so far (accepted); the outcome follows as a request.progress event. Rejects with an RpcError for an error the server itself answers. */
	submit(method: string, params: unknown, requestId: string): Promise<RequestProgress>;
	/** GET /api/requests/<id>: the progress of a request, or null when the server does not know it (any more). */
	requestStatus(requestId: string): Promise<RequestProgress | null>;
	login(email: string, password: string): Promise<AccountResponse>;
	logout(): Promise<void>;
	me(): Promise<AccountResponse | null>;
	site(): Promise<SiteInfo>;
	register(email: string, name: string): Promise<void>;
	forgot(email: string): Promise<void>;
	setPassword(token: string, password: string): Promise<PasswordResult>;
	account(): Promise<AccountDetails>;
	/** A new link token replaces the old one and disconnects the desktop that uses it. */
	createLinkToken(): Promise<LinkTokenResult>;
	deleteAccount(password: string): Promise<void>;
	adminAccounts(): Promise<AdminAccount[]>;
	adminChange(id: string, change: AdminChange): Promise<void>;
	/** POST /api/attachments (multipart: `file`, `nodeId`); `onProgress` gets 0..1. */
	upload(nodeId: string, file: File, onProgress: (fraction: number) => void): UploadHandle;
	openEvents(handlers: EventSourceHandlers): EventSourceHandle;
}

let transport: Transport | null = null;
let unauthorizedHandler: () => void = () => {};

export function setTransport(t: Transport): void { transport = t; }
export function getTransport(): Transport {
	if (!transport) throw new Error('Transport not initialised');
	return transport;
}
export function setUnauthorizedHandler(h: () => void): void { unauthorizedHandler = h; }
export function notifyUnauthorized(): void { unauthorizedHandler(); }

export async function rpc<T>(method: string, params: unknown = {}): Promise<T> {
	return (await getTransport().rpc(method, params)) as T;
}

let nextId = 1;
export function newRequestId(): number { return nextId++; }

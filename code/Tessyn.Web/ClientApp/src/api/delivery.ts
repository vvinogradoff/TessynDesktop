import { useSyncExternalStore } from 'react';
import { subscribeEvents } from '../state/bus';
import { IDLE, isFinal, reduceDelivery, retryWarning, startsRetrying } from '../lib/delivery';
import type { DeliveryEvent, DeliveryState, RequestProgress } from '../lib/delivery';
import { getTransport, RpcError } from './rpc';
import type { EventFrame } from './types';

/** Waits for the outcome of a delivered action: ask the server if no event came, and give up at last. Mutable so tests can shrink it. */
export const deliveryTiming = {
	/** First "what became of it?" check after the request was accepted. */
	pollFirstMs: 15_000,
	pollEveryMs: 10_000,
	/** Beyond the server's whole retry budget (5 attempts, 30 s timeouts, backoff) the request is reported lost. */
	giveUpMs: 5 * 60_000,
};

const CODE_LOST = -32603;

/** Thrown when an action is started again while it is still being delivered; the UI ignores it (the button is disabled anyway). */
export class BusyError extends Error {
	constructor() {
		super('Already sending');
		this.name = 'BusyError';
	}
}

const states = new Map<string, DeliveryState>();
const listeners = new Set<() => void>();
let warn: (text: string) => void = () => {};

/** The place that shows a warning toast (set by the app provider). */
export function setDeliveryWarning(fn: (text: string) => void): void { warn = fn; }

function apply(key: string, event: DeliveryEvent): void {
	const before = states.get(key) ?? IDLE;
	const after = reduceDelivery(before, event);
	if (after === before) return;
	if (after.phase === 'idle') states.delete(key); else states.set(key, after);
	if (startsRetrying(before, after)) warn(retryWarning(after));
	for (const l of [...listeners]) l();
}

/** The delivery state of an action key (see `deliver`); idle when nothing is in flight. */
export function deliveryState(key: string): DeliveryState { return states.get(key) ?? IDLE; }

function subscribe(fn: () => void): () => void {
	listeners.add(fn);
	return () => { listeners.delete(fn); };
}

/** The live delivery state of an action key, for a button. */
export function useDelivery(key: string): DeliveryState {
	return useSyncExternalStore(subscribe, () => deliveryState(key), () => IDLE);
}

function newId(): string {
	if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') return crypto.randomUUID();
	return `${Date.now().toString(36)}-${Math.random().toString(36).slice(2)}-${Math.random().toString(36).slice(2)}`;
}

function toError(progress: RequestProgress): RpcError {
	return new RpcError(progress.error?.code ?? CODE_LOST, progress.error?.message ?? 'The request failed');
}

interface Waiter { promise: Promise<RequestProgress>; stop(): void }

/** Collects `request.progress` events of one request id; asks the server when none arrives; gives up at the end of the budget. */
function waitFor(key: string, requestId: string): Waiter {
	let settle: (p: RequestProgress) => void = () => {};
	let fail: (e: unknown) => void = () => {};
	const promise = new Promise<RequestProgress>((resolve, reject) => { settle = resolve; fail = reject; });
	promise.catch(() => {}); // a failure that lands while the submit is still in flight is read later
	let stopped = false;
	let pollTimer: ReturnType<typeof setTimeout> | undefined;
	let giveUpTimer: ReturnType<typeof setTimeout> | undefined;
	let polling = false;

	const take = (progress: RequestProgress) => {
		if (stopped) return;
		apply(key, { type: 'progress', progress });
		if (isFinal(progress)) settle(progress);
	};

	const poll = async () => {
		if (stopped || polling) return;
		polling = true;
		try {
			const progress = await getTransport().requestStatus(requestId);
			if (stopped) return;
			if (progress === null) { fail(new RpcError(CODE_LOST, 'The server lost track of this request - check the result before sending again')); return; }
			take(progress);
		} catch {
			// The network may be down for a moment; the next poll or the event stream will tell.
		} finally {
			polling = false;
		}
		if (!stopped) pollTimer = setTimeout(() => void poll(), deliveryTiming.pollEveryMs);
	};

	const off = subscribeEvents((frame: EventFrame) => {
		if (frame.method === 'resync') { void poll(); return; }
		if (frame.method !== 'request.progress') return;
		const p = frame.params as RequestProgress | undefined;
		if (p && p.requestId === requestId) take(p);
	});
	pollTimer = setTimeout(() => void poll(), deliveryTiming.pollFirstMs);
	giveUpTimer = setTimeout(() => fail(new RpcError(CODE_LOST, 'No answer from the desktop - check the result before sending again')), deliveryTiming.giveUpMs);

	return {
		promise,
		stop() { stopped = true; off(); clearTimeout(pollTimer); clearTimeout(giveUpTimer); },
	};
}

/**
 * Delivers a mutating call: disables the action's button at once (`key`), hands the call to the server with a request id, then
 * follows it to the desktop (accepted, retry n/m) until it is done. Resolves with the daemon's result; rejects with an RpcError when the
 * server or the desktop refused it or the delivery failed; the button is idle again either way.
 */
export async function deliver<T>(key: string, method: string, params: unknown): Promise<T> {
	if (deliveryState(key).phase !== 'idle') throw new BusyError();
	apply(key, { type: 'start' });
	const requestId = newId();
	const waiter = waitFor(key, requestId);
	try {
		const accepted = await getTransport().submit(method, params, requestId);
		if (isFinal(accepted)) {
			// A repeat of an id the server already finished (the first POST got through after all).
			if (accepted.state === 'failed') throw toError(accepted);
			return accepted.result as T;
		}
		apply(key, { type: 'progress', progress: accepted });
		const final = await waiter.promise;
		if (final.state === 'failed') throw toError(final);
		return final.result as T;
	} finally {
		waiter.stop();
		apply(key, { type: 'finish' });
	}
}

/** Test hook: forgets every state (a test starts clean). */
export function resetDeliveries(): void {
	states.clear();
	for (const l of [...listeners]) l();
}

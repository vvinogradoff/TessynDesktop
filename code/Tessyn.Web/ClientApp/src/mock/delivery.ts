import { RpcError } from '../api/rpc';
import type { RequestProgress } from '../lib/delivery';
import type { MockDaemon } from './daemon';

const LATENCY_MS = 60;
const MAX_ATTEMPTS = 5;

interface Held { requestId: string; method: string; params: Record<string, unknown> }

/**
 * The relay's two-phase delivery for the mock: a mutating call is accepted after the usual latency, then run on the mock daemon and
 * reported as `request.progress` events. Test hooks (window.__mock) hold a delivery, show a retry count, finish or fail it, and
 * drop its events (so only the SPA's own status poll can learn the outcome).
 */
export class MockDelivery {
	private hold = false;
	private dropEvents = false;
	private held: Held[] = [];
	private readonly outcomes = new Map<string, RequestProgress>();

	constructor(private readonly daemon: MockDaemon) {}

	submit(method: string, params: unknown, requestId: string): Promise<RequestProgress> {
		return new Promise((resolve) => {
			window.setTimeout(() => {
				const known = this.outcomes.get(requestId);
				if (known) { resolve(known); return; }
				const accepted: RequestProgress = { requestId, state: 'accepted', attempt: 0, maxAttempts: MAX_ATTEMPTS };
				this.outcomes.set(requestId, accepted);
				// The delivery is forwarded in the same task that accepts it, so a test hook run on sight of "accepted" always finds it held.
				resolve(accepted);
				this.start({ requestId, method, params: (params ?? {}) as Record<string, unknown> });
			}, LATENCY_MS);
		});
	}

	requestStatus(requestId: string): Promise<RequestProgress | null> {
		return new Promise((resolve) => { window.setTimeout(() => resolve(this.outcomes.get(requestId) ?? null), LATENCY_MS); });
	}

	private report(progress: RequestProgress): void {
		this.outcomes.set(progress.requestId, progress);
		if (!this.dropEvents) this.daemon.emit('request.progress', progress);
	}

	private start(h: Held): void {
		this.report({ requestId: h.requestId, state: 'forwarding', attempt: 1, maxAttempts: MAX_ATTEMPTS });
		if (this.hold) { this.held.push(h); return; }
		this.run(h);
	}

	private run(h: Held): void {
		try {
			const result = this.daemon.handle(h.method, h.params);
			this.report({ requestId: h.requestId, state: 'done', attempt: 1, maxAttempts: MAX_ATTEMPTS, result });
		} catch (e) {
			const code = e instanceof RpcError ? e.code : -32603;
			const message = e instanceof Error ? e.message : String(e);
			this.report({ requestId: h.requestId, state: 'failed', attempt: 1, maxAttempts: MAX_ATTEMPTS, error: { code, message } });
		}
	}

	// ---- test hooks ------------------------------------------------------------------------------------------------
	/** While on, a delivery stays "forwarding" until `release`, `fail` or `progress`. */
	setHold(on: boolean): void { this.hold = on; }

	/** While on, progress events are not sent (the outcome is still kept for the status poll). */
	setDropEvents(on: boolean): void { this.dropEvents = on; }

	/** Reports a retry (or another state) for every held delivery. */
	progress(state: RequestProgress['state'], attempt: number): void {
		for (const h of this.held) this.report({ requestId: h.requestId, state, attempt, maxAttempts: MAX_ATTEMPTS });
	}

	/** Runs every held delivery on the mock daemon (the desktop took it). */
	release(): void {
		const held = this.held;
		this.held = [];
		for (const h of held) this.run(h);
	}

	/** Fails every held delivery with an error the way the server reports it after its last attempt. */
	fail(message: string, code = -32001): void {
		const held = this.held;
		this.held = [];
		for (const h of held) this.report({ requestId: h.requestId, state: 'failed', attempt: MAX_ATTEMPTS, maxAttempts: MAX_ATTEMPTS, error: { code, message } });
	}
}

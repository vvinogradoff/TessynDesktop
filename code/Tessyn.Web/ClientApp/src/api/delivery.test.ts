import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { publishEvent } from '../state/bus';
import type { RequestProgress } from '../lib/delivery';
import { BusyError, deliver, deliveryState, deliveryTiming, resetDeliveries, setDeliveryWarning } from './delivery';
import { RpcError, setTransport } from './rpc';
import type { Transport } from './rpc';

const MAX = 5;
const progress = (requestId: string, state: RequestProgress['state'], extra: Partial<RequestProgress> = {}): RequestProgress =>
	({ requestId, state, attempt: 1, maxAttempts: MAX, ...extra });

interface Fake { transport: Transport; submitted: { method: string; params: unknown; requestId: string }[]; status: Map<string, RequestProgress | null> }

function fakeTransport(submit?: (requestId: string) => Promise<RequestProgress>): Fake {
	const submitted: Fake['submitted'] = [];
	const status = new Map<string, RequestProgress | null>();
	const transport = {
		submit: async (method: string, params: unknown, requestId: string) => {
			submitted.push({ method, params, requestId });
			return submit ? submit(requestId) : progress(requestId, 'accepted', { attempt: 0 });
		},
		requestStatus: async (requestId: string) => status.get(requestId) ?? null,
	} as unknown as Transport;
	setTransport(transport);
	return { transport, submitted, status };
}

const emit = (p: RequestProgress) => publishEvent({ method: 'request.progress', params: p });
const tick = () => vi.advanceTimersByTimeAsync(0);

describe('deliver', () => {
	const saved = { ...deliveryTiming };
	beforeEach(() => { vi.useFakeTimers(); resetDeliveries(); });
	afterEach(() => { vi.useRealTimers(); Object.assign(deliveryTiming, saved); setDeliveryWarning(() => {}); });

	it('disables the action before the network call, shows accepted, and resolves with the daemon result on done', async () => {
		const fake = fakeTransport();
		const call = deliver<{ queued: boolean }>('send:n1', 'session.send', { text: 'hi' });
		expect(deliveryState('send:n1').phase).toBe('sending');   // synchronously, before the POST finished

		await tick();
		const { requestId, method } = fake.submitted[0];
		expect(method).toBe('session.send');
		expect(deliveryState('send:n1').phase).toBe('accepted');

		emit(progress(requestId, 'done', { result: { queued: true } }));
		await expect(call).resolves.toEqual({ queued: true });
		expect(deliveryState('send:n1').phase).toBe('idle');
	});

	it('shows the retry number, warns once, and ends idle on done', async () => {
		const fake = fakeTransport();
		const warnings: string[] = [];
		setDeliveryWarning((t) => warnings.push(t));
		const call = deliver('reply:n1', 'attention.reply', {});
		await tick();
		const id = fake.submitted[0].requestId;

		emit(progress(id, 'forwarding'));
		emit(progress(id, 'retrying', { attempt: 2 }));
		expect(deliveryState('reply:n1')).toEqual({ phase: 'retrying', attempt: 2, maxAttempts: MAX });
		emit(progress(id, 'retrying', { attempt: 3 }));
		expect(warnings).toHaveLength(1);
		expect(warnings[0]).toContain('2/5');

		emit(progress(id, 'done', { attempt: 3, result: {} }));
		await call;
		expect(deliveryState('reply:n1').phase).toBe('idle');
	});

	it('rejects with the server error on failed and the button is idle again', async () => {
		const fake = fakeTransport();
		const call = deliver('send:n1', 'session.send', {});
		const assertion = expect(call).rejects.toMatchObject({ code: -32001, message: 'Daemon offline' });
		await tick();

		emit(progress(fake.submitted[0].requestId, 'failed', { attempt: 5, error: { code: -32001, message: 'Daemon offline' } }));
		await assertion;
		expect(deliveryState('send:n1').phase).toBe('idle');
	});

	it('rejects when the server itself refuses the call (invalid params) and is idle again', async () => {
		fakeTransport(async () => { throw new RpcError(-32602, 'Invalid params'); });
		await expect(deliver('send:n1', 'session.send', {})).rejects.toMatchObject({ code: -32602 });
		expect(deliveryState('send:n1').phase).toBe('idle');
	});

	it('refuses a second start while the first is in flight', async () => {
		const fake = fakeTransport();
		const first = deliver('send:n1', 'session.send', {});
		await tick();
		await expect(deliver('send:n1', 'session.send', {})).rejects.toBeInstanceOf(BusyError);
		expect(fake.submitted).toHaveLength(1);
		emit(progress(fake.submitted[0].requestId, 'done'));
		await first;
	});

	it('ignores progress of other requests', async () => {
		const fake = fakeTransport();
		const call = deliver('send:n1', 'session.send', {});
		await tick();
		emit(progress('someone-else', 'done'));
		expect(deliveryState('send:n1').phase).toBe('accepted');
		emit(progress(fake.submitted[0].requestId, 'done'));
		await call;
	});

	it('learns an outcome whose event was lost by asking the server', async () => {
		deliveryTiming.pollFirstMs = 1000;
		deliveryTiming.pollEveryMs = 1000;
		const fake = fakeTransport();
		const call = deliver<{ ok: boolean }>('send:n1', 'session.send', {});
		await tick();
		fake.status.set(fake.submitted[0].requestId, progress(fake.submitted[0].requestId, 'done', { result: { ok: true } }));

		await vi.advanceTimersByTimeAsync(1100);

		await expect(call).resolves.toEqual({ ok: true });
		expect(deliveryState('send:n1').phase).toBe('idle');
	});

	it('asks the server again after a resync and fails when the server no longer knows the request', async () => {
		fakeTransport();
		const call = deliver('send:n1', 'session.send', {});
		const assertion = expect(call).rejects.toMatchObject({ message: expect.stringContaining('lost track') });
		await tick();

		publishEvent({ method: 'resync' });
		await tick();

		await assertion;
		expect(deliveryState('send:n1').phase).toBe('idle');
	});

	it('gives up at the end of the budget', async () => {
		deliveryTiming.pollFirstMs = 10 * 60_000;
		deliveryTiming.giveUpMs = 5000;
		fakeTransport();
		const call = deliver('send:n1', 'session.send', {});
		const assertion = expect(call).rejects.toMatchObject({ message: expect.stringContaining('No answer') });
		await tick();

		await vi.advanceTimersByTimeAsync(5100);

		await assertion;
		expect(deliveryState('send:n1').phase).toBe('idle');
	});

	it('takes the outcome of a request the server had already finished (a repeated POST)', async () => {
		fakeTransport(async (id) => progress(id, 'done', { result: { queued: false } }));
		await expect(deliver('send:n1', 'session.send', {})).resolves.toEqual({ queued: false });
		expect(deliveryState('send:n1').phase).toBe('idle');
	});

	it('uses an event that arrives before the POST answer', async () => {
		let release: (p: RequestProgress) => void = () => {};
		let submittedId = '';
		fakeTransport((id) => { submittedId = id; return new Promise((resolve) => { release = resolve; }); });
		const call = deliver('send:n1', 'session.send', {});
		await tick();

		emit(progress(submittedId, 'done', { result: 7 }));
		release(progress(submittedId, 'accepted', { attempt: 0 }));

		await expect(call).resolves.toBe(7);
	});
});

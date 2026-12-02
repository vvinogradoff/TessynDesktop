import { describe, expect, it } from 'vitest';
import { deliveryLabel, IDLE, isBusy, reduceDelivery, retryWarning, startsRetrying } from './delivery';
import type { DeliveryState, RequestProgress } from './delivery';

const progress = (state: RequestProgress['state'], attempt = 1): RequestProgress => ({ requestId: 'r', state, attempt, maxAttempts: 5 });
const step = (s: DeliveryState, state: RequestProgress['state'], attempt = 1) => reduceDelivery(s, { type: 'progress', progress: progress(state, attempt) });

describe('delivery state machine', () => {
	it('is idle, then sending the moment the action starts', () => {
		const sending = reduceDelivery(IDLE, { type: 'start' });
		expect(sending.phase).toBe('sending');
		expect(isBusy(sending)).toBe(true);
		expect(isBusy(IDLE)).toBe(false);
	});

	it('does not start twice', () => {
		const sending = reduceDelivery(IDLE, { type: 'start' });
		expect(reduceDelivery(sending, { type: 'start' })).toBe(sending);
	});

	it('shows "…" once the server has the request and the desktop is next', () => {
		const accepted = step(reduceDelivery(IDLE, { type: 'start' }), 'accepted', 0);
		expect(accepted.phase).toBe('accepted');
		expect(deliveryLabel(accepted, 'Send')).toBe('…');
		expect(step(accepted, 'forwarding').phase).toBe('accepted');
	});

	it('shows the retry number while the server retries and keeps it when the next attempt starts forwarding', () => {
		let s = step(reduceDelivery(IDLE, { type: 'start' }), 'forwarding');
		s = step(s, 'retrying', 2);
		expect(s).toEqual({ phase: 'retrying', attempt: 2, maxAttempts: 5 });
		expect(deliveryLabel(s, 'Send')).toBe('Retrying 2/5…');
		expect(step(s, 'forwarding', 2)).toBe(s);
		expect(step(s, 'retrying', 3).attempt).toBe(3);
	});

	it('is idle again on done and on failed', () => {
		const sending = reduceDelivery(IDLE, { type: 'start' });
		expect(step(sending, 'done')).toBe(IDLE);
		expect(step(step(sending, 'retrying', 2), 'failed', 5)).toBe(IDLE);
		expect(reduceDelivery(sending, { type: 'finish' })).toBe(IDLE);
	});

	it('ignores progress when nothing is in flight', () => {
		expect(step(IDLE, 'retrying', 2)).toBe(IDLE);
	});

	it('keeps the button label while sending (the tap landed, the label has not changed yet)', () => {
		expect(deliveryLabel(reduceDelivery(IDLE, { type: 'start' }), 'Send')).toBe('Send');
	});

	it('tells the first move into retrying only once', () => {
		const forwarding = step(reduceDelivery(IDLE, { type: 'start' }), 'forwarding');
		const retrying = step(forwarding, 'retrying', 2);
		expect(startsRetrying(forwarding, retrying)).toBe(true);
		expect(startsRetrying(retrying, step(retrying, 'retrying', 3))).toBe(false);
		expect(retryWarning(retrying)).toContain('2/5');
	});
});

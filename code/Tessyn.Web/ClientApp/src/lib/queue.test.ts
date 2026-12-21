import { describe, expect, it } from 'vitest';
import type { SessionQueueResult, SessionStateDto } from '../api/types';
import { initialState, reduce } from '../state/appState';
import { sendNowLabel, splitQueue, stopNoticeText, stopOffered } from './queue';

const state = (patch: Partial<SessionStateDto> = {}): SessionStateDto => ({ id: 'n', running: false, streamingAlive: false, favorite: false, hasDraft: false, ...patch });
const queue = (...states: Array<'queued' | 'held'>): SessionQueueResult =>
	({ nodeId: 'n', onHold: false, sendNow: 'interrupt', items: states.map((s, i) => ({ id: `i${i}`, state: s, source: 'web', firstLine: 'x', queuedAtUtc: '2026-12-21T10:00:00Z' })) });

describe('stop notice (FR.12.38)', () => {
	it('leaves zero parts out', () => {
		expect(stopNoticeText({ stopped: true, notSent: 2, held: 3, workersStopped: 4 })).toBe('Stopped. 2 messages not sent, 3 held until your next message, 4 workers stopped.');
		expect(stopNoticeText({ stopped: true, held: 1 })).toBe('Stopped. 1 held until your next message.');
		expect(stopNoticeText({ stopped: true, notSent: 1, held: 0, workersStopped: 1 })).toBe('Stopped. 1 message not sent, 1 worker stopped.');
		expect(stopNoticeText({ stopped: false, notSent: 0, held: 0, workersStopped: 0 })).toBe('Stopped.');
		expect(stopNoticeText({ stopped: true })).toBe('Stopped.');
	});
});

describe('queue helpers', () => {
	it('offers Stop for a running or queued turn or a running worker, not for held items alone', () => {
		expect(stopOffered(state(), null)).toBe(false);
		expect(stopOffered(state({ running: true }), null)).toBe(true);
		expect(stopOffered(state(), queue('queued'))).toBe(true);
		expect(stopOffered(state({ runningWorkerCount: 1 }), null)).toBe(true);
		expect(stopOffered(state(), queue('held'))).toBe(false);
	});

	it('labels Send now by its mode and splits held rows', () => {
		expect(sendNowLabel('inject')).toBe('Send now (into the running turn)');
		expect(sendNowLabel('interrupt')).toBe('Send now (stops the running turn)');
		const s = splitQueue(queue('queued', 'held'));
		expect([s.queued.length, s.held.length]).toEqual([1, 1]);
	});
});

describe('pending bubbles beside the strip', () => {
	const open = () => reduce(initialState('tree'), { type: 'openStart', id: 'n' });
	const add = (s: ReturnType<typeof open>, id: string, createdAt: number) =>
		reduce(s, { type: 'pendingAdd', nodeId: 'n', msg: { id, text: id, queued: false, baseIndex: -1, createdAt } });

	it('keeps the queued bubble while the daemon has no queue, and drops it once the strip is read', () => {
		let s = reduce(add(open(), 'a', 1), { type: 'pendingQueued', nodeId: 'n', id: 'a' });
		expect(s.session!.pending.map((p) => p.queued)).toEqual([true]);
		s = reduce(s, { type: 'queue', result: queue('queued') });
		expect(s.session!.pending).toEqual([]);
		s = reduce(add(s, 'b', 2), { type: 'pendingQueued', nodeId: 'n', id: 'b' });
		expect(s.session!.pending).toEqual([]);
	});

	it('drops what was sent before a Stop', () => {
		const s = reduce(add(add(open(), 'old', 1), 'new', 10), { type: 'pendingDropBefore', nodeId: 'n', before: 5 });
		expect(s.session!.pending.map((p) => p.id)).toEqual(['new']);
	});

	it('clears only the notice of its own timer', () => {
		let s = reduce(open(), { type: 'stopNotice', nodeId: 'n', notice: { token: 2, text: 'Stopped.' } });
		s = reduce(s, { type: 'stopNoticeClear', nodeId: 'n', token: 1 });
		expect(s.session!.stopNotice?.text).toBe('Stopped.');
		expect(reduce(s, { type: 'stopNoticeClear', nodeId: 'n' }).session!.stopNotice).toBeNull();
	});
});

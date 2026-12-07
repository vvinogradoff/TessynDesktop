import { describe, expect, it } from 'vitest';
import type { SessionStateDto, TreeDirectoryDto, TreeSessionDto, TreeWorkersResult } from '../api/types';
import { initialState, reduce } from '../state/appState';
import { expandedSupervisorIds, reloadExpandedWorkers, supervisorKey } from './treeWorkers';

// TC.15.14 (Tessyn Web): FR.15.24 re-parents a session; on tree.changed the worker lists of expanded supervisors are reloaded.

const st: SessionStateDto = { id: '', running: false, streamingAlive: false, favorite: false, hasDraft: false };
const row = (id: string, workerCount = 0): TreeSessionDto => ({ id, name: id, workerCount, state: { ...st, id } });
const dir = (sessions: TreeSessionDto[]): TreeDirectoryDto => ({ id: 'd', label: 'd', isExpanded: true, groups: [], sessions });

/** A fake daemon: `workersOf` is what tree.workers answers; the snapshot is passed in by the test. */
function fetcher(workersOf: Record<string, TreeSessionDto[]>, calls: string[] = []) {
	return async (supervisorId: string): Promise<TreeWorkersResult> => {
		calls.push(supervisorId);
		return { supervisorId, workers: workersOf[supervisorId] ?? [] };
	};
}

describe('tree refresh reloads worker lists (FR.15.24, TC.15.14)', () => {
	const expanded = (...ids: string[]) => (key: string) => ids.map(supervisorKey).includes(key);

	it('a worker moved under an expanded supervisor shows after tree.changed', async () => {
		let s = initialState('tree');
		s = reduce(s, { type: 'treeSync', directories: [dir([row('sup', 1)])], workers: { sup: [row('w1')] } });
		expect(s.workers.sup.map((w) => w.id)).toEqual(['w1']);

		// move_session(nodeId: 'w2', under: 'sup'): w2 leaves the top level, sup now has two workers.
		const snapshot = [dir([row('sup', 2)])];
		const workers = await reloadExpandedWorkers(snapshot, s.workers, expanded('sup'), fetcher({ sup: [row('w1'), row('w2')] }));
		s = reduce(s, { type: 'treeSync', directories: snapshot, workers });
		expect(s.workers.sup.map((w) => w.id)).toEqual(['w1', 'w2']);
	});

	it('a worker moved to the top level leaves the expanded supervisor and joins the top-level rows', async () => {
		let s = initialState('tree');
		s = reduce(s, { type: 'treeSync', directories: [dir([row('sup', 2)])], workers: { sup: [row('w1'), row('w2')] } });

		const snapshot = [dir([row('sup', 1), row('w2')])];
		const workers = await reloadExpandedWorkers(snapshot, s.workers, expanded('sup'), fetcher({ sup: [row('w1')] }));
		s = reduce(s, { type: 'treeSync', directories: snapshot, workers });
		expect(s.workers.sup.map((w) => w.id)).toEqual(['w1']);
		expect(s.tree[0].sessions.map((x) => x.id)).toEqual(['sup', 'w2']);
	});

	it('drops the cached list of a collapsed supervisor and does not reload it', async () => {
		const calls: string[] = [];
		const snapshot = [dir([row('a', 1), row('b', 1)])];
		const workers = await reloadExpandedWorkers(snapshot, { a: [row('old')], b: [row('old2')] }, expanded('b'), fetcher({ b: [row('new')] }, calls));
		expect(calls).toEqual(['b']);
		expect(Object.keys(workers)).toEqual(['b']);
		expect(workers.b.map((w) => w.id)).toEqual(['new']);
	});

	it('does not reload an expanded supervisor that no longer has workers', async () => {
		const calls: string[] = [];
		const workers = await reloadExpandedWorkers([dir([row('sup', 0)])], { sup: [row('w1')] }, expanded('sup'), fetcher({}, calls));
		expect(calls).toEqual([]);
		expect(workers).toEqual({});
	});

	it('finds expanded supervisors inside groups', () => {
		const d: TreeDirectoryDto = { ...dir([]), groups: [{ id: 'g', name: 'g', isExpanded: true, sessions: [row('x', 2)], groups: [{ id: 'g2', name: 'g2', isExpanded: true, groups: [], sessions: [row('y', 1)] }] }] };
		expect(expandedSupervisorIds([d], expanded('x', 'y'))).toEqual(['x', 'y']);
	});

	it('keeps the previous list when a reload fails', async () => {
		const prev = { sup: [row('w1')] };
		const workers = await reloadExpandedWorkers([dir([row('sup', 1)])], prev, expanded('sup'), async () => { throw new Error('offline'); });
		expect(workers.sup).toBe(prev.sup);
	});
});

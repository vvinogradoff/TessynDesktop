import { describe, expect, it } from 'vitest';
import type { SessionStateDto, TreeDirectoryDto, TreeSessionDto, TreeWorkersResult } from '../api/types';
import { initialState, reduce } from '../state/appState';
import { expandedSupervisorIds, mergeWorkerCache, reloadExpandedWorkers, runTreeRefresh, supervisorKey } from './treeWorkers';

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
		s = reduce(s, { type: 'treeSync', directories: [dir([row('sup', 1)])], refreshed: { sup: [row('w1')] }, expandedNow: ['sup'], held: [] });
		expect(s.workers.sup.map((w) => w.id)).toEqual(['w1']);

		// move_session(nodeId: 'w2', under: 'sup'): w2 leaves the top level, sup now has two workers.
		const snapshot = [dir([row('sup', 2)])];
		const workers = await reloadExpandedWorkers(snapshot, s.workers, expanded('sup'), fetcher({ sup: [row('w1'), row('w2')] }));
		s = reduce(s, { type: 'treeSync', directories: snapshot, refreshed: workers, expandedNow: ['sup'], held: [] });
		expect(s.workers.sup.map((w) => w.id)).toEqual(['w1', 'w2']);
	});

	it('a worker moved to the top level leaves the expanded supervisor and joins the top-level rows', async () => {
		let s = initialState('tree');
		s = reduce(s, { type: 'treeSync', directories: [dir([row('sup', 2)])], refreshed: { sup: [row('w1'), row('w2')] }, expandedNow: ['sup'], held: [] });

		const snapshot = [dir([row('sup', 1), row('w2')])];
		const workers = await reloadExpandedWorkers(snapshot, s.workers, expanded('sup'), fetcher({ sup: [row('w1')] }));
		s = reduce(s, { type: 'treeSync', directories: snapshot, refreshed: workers, expandedNow: ['sup'], held: [] });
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

	describe('dispatch-time merge', () => {
		const snap = [dir([row('a', 1), row('b', 1), row('c', 0)])];
		const none = new Set<string>();

		it('keeps the list of a supervisor expanded during the refresh', () => {
			// The refresh decided on {} (nothing expanded); the user expanded "a" and its list arrived before the dispatch.
			const merged = mergeWorkerCache({ a: [row('wa')] }, {}, snap, new Set(['a']), none);
			expect(Object.keys(merged)).toEqual(['a']);
		});

		it('through the reducer: an expand during an in-flight refresh survives the treeSync', async () => {
			let s = reduce(initialState('tree'), { type: 'treeSync', directories: snap, refreshed: {}, expandedNow: [], held: [] });
			let release!: () => void;
			const gate = new Promise<void>((r) => { release = r; });
			let expandedNow: string[] = [];   // the expansion store, read at dispatch time

			// The refresh starts with nothing expanded and waits on the daemon.
			const refresh = (async () => {
				const refreshed = await reloadExpandedWorkers(snap, s.workers, () => false, fetcher({}));
				await gate;
				s = reduce(s, { type: 'treeSync', directories: snap, refreshed, expandedNow, held: [] });
			})();

			// Meanwhile the user expands "a" and loadWorkers lands.
			expandedNow = ['a'];
			s = reduce(s, { type: 'workers', supervisorId: 'a', workers: [row('wa')] });
			release();
			await refresh;
			expect(s.workers.a.map((w) => w.id)).toEqual(['wa']);
		});

		it('drops the list of a collapsed supervisor, and of an expanded one with no workers left', () => {
			const merged = mergeWorkerCache({ a: [row('x')], c: [row('y')] }, {}, snap, new Set(['c']), none);
			expect(merged).toEqual({});
		});

		it('lists the search projection holds survive a refresh, and refreshed lists win', () => {
			const merged = mergeWorkerCache({ a: [row('old-a')], b: [row('old-b')] }, { b: [row('new-b')] }, snap, new Set(['b']), new Set(['a']));
			expect(merged.a.map((w) => w.id)).toEqual(['old-a']);
			expect(merged.b.map((w) => w.id)).toEqual(['new-b']);
		});
	});

	describe('overlapping refreshes (runTreeRefresh)', () => {
		it('an older refresh resolving after a newer one is dropped, snapshot and workers together', async () => {
			let s = initialState('tree');
			const seq = { current: 0 };
			const oldSnap = [dir([row('sup', 1)])];
			const newSnap = [dir([row('sup', 2)])];
			let releaseOld!: () => void;
			const oldGate = new Promise<void>((r) => { releaseOld = r; });
			let call = 0;
			const deps = (snap: TreeDirectoryDto[], workers: TreeSessionDto[], gate?: Promise<void>) => ({
				seq,
				fetchSnapshot: async () => ({ version: ++call, directories: snap }),
				fetchWorkers: async (supervisorId: string): Promise<TreeWorkersResult> => { await gate; return { supervisorId, workers }; },
				isExpanded: (k: string) => k === supervisorKey('sup'),
				currentWorkers: () => s.workers,
				held: () => new Set<string>(),
				apply: (directories: TreeDirectoryDto[], refreshed: Record<string, TreeSessionDto[]>, expandedNow: string[], held: string[]) => {
					s = reduce(s, { type: 'treeSync', directories, refreshed, expandedNow, held });
				},
			});

			const older = runTreeRefresh(deps(oldSnap, [row('w1')], oldGate));   // slow tree.workers
			await Promise.resolve();
			await new Promise((r) => setTimeout(r, 0));
			await runTreeRefresh(deps(newSnap, [row('w1'), row('w2')]));         // newer, finishes first
			releaseOld();
			await older;

			expect(s.tree[0].sessions[0].workerCount).toBe(2);
			expect(s.workers.sup.map((w) => w.id)).toEqual(['w1', 'w2']);
		});

		it('a refresh superseded while its snapshot is in flight applies nothing', async () => {
			let s = initialState('tree');
			const seq = { current: 0 };
			const applied: number[] = [];
			const slow = runTreeRefresh({
				seq, fetchSnapshot: () => new Promise((r) => setTimeout(() => r({ version: 1, directories: [dir([row('x')])] }), 20)),
				fetchWorkers: fetcher({}), isExpanded: () => false, currentWorkers: () => s.workers, held: () => new Set(),
				apply: () => { applied.push(1); },
			});
			await runTreeRefresh({
				seq, fetchSnapshot: async () => ({ version: 2, directories: [dir([row('y')])] }),
				fetchWorkers: fetcher({}), isExpanded: () => false, currentWorkers: () => s.workers, held: () => new Set(),
				apply: (directories) => { s = reduce(s, { type: 'tree', directories }); applied.push(2); },
			});
			await slow;
			expect(applied).toEqual([2]);
			expect(s.tree[0].sessions[0].id).toBe('y');
		});
	});
});

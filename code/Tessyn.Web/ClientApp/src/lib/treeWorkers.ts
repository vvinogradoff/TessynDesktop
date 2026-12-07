import type { TreeDirectoryDto, TreeGroupDto, TreeSessionDto, TreeSnapshotResult, TreeWorkersResult } from '../api/types';

// FR.15.24: a re-parented session changes which supervisor lists it. `tree.snapshot` carries only the
// top-level rows and a worker count, so a tree refresh also reloads the worker lists of the supervisors
// the user has expanded, and drops the cached lists of the others (the next expand loads them).

/** The expansion key of a supervisor row (shared with the tree tab). */
export const supervisorKey = (id: string): string => `sup:${id}`;

function collect(sessions: TreeSessionDto[], groups: TreeGroupDto[], out: TreeSessionDto[]): void {
	out.push(...sessions);
	for (const g of groups) collect(g.sessions, g.groups, out);
}

/** The ids of the top-level sessions of a snapshot that have workers and are expanded. */
export function expandedSupervisorIds(directories: TreeDirectoryDto[], isExpanded: (key: string) => boolean): string[] {
	const all: TreeSessionDto[] = [];
	for (const d of directories) collect(d.sessions, d.groups, all);
	return all.filter((s) => s.workerCount > 0 && isExpanded(supervisorKey(s.id))).map((s) => s.id);
}

export interface WorkerLists { [supervisorId: string]: TreeSessionDto[] }

/**
 * The worker cache after a refresh: a fresh list for every expanded supervisor, nothing for the rest.
 * A supervisor whose reload failed keeps its previous list.
 */
export async function reloadExpandedWorkers(
	directories: TreeDirectoryDto[],
	previous: WorkerLists,
	isExpanded: (key: string) => boolean,
	fetchWorkers: (supervisorId: string) => Promise<TreeWorkersResult>,
): Promise<WorkerLists> {
	const ids = expandedSupervisorIds(directories, isExpanded);
	const results = await Promise.allSettled(ids.map((id) => fetchWorkers(id)));
	const next: WorkerLists = {};
	ids.forEach((id, i) => {
		const r = results[i];
		if (r.status === 'fulfilled') next[id] = r.value.workers;
		else if (previous[id]) next[id] = previous[id];
	});
	return next;
}

/**
 * The worker cache a tree refresh leaves behind, decided against the cache and the expansion state at DISPATCH time:
 * the refreshed lists win; a list loaded meanwhile (the user expanded a supervisor during the refresh) is kept when
 * that supervisor is expanded now and still has workers; a list the search projection needs is kept; the rest is dropped,
 * so the next expand reloads it.
 */
export function mergeWorkerCache(
	current: WorkerLists,
	refreshed: WorkerLists,
	directories: TreeDirectoryDto[],
	expandedNow: ReadonlySet<string>,
	held: ReadonlySet<string>,
): WorkerLists {
	const withWorkers = new Set<string>();
	const all: TreeSessionDto[] = [];
	for (const d of directories) collect(d.sessions, d.groups, all);
	for (const s of all) if (s.workerCount > 0) withWorkers.add(s.id);

	const next: WorkerLists = {};
	for (const [id, list] of Object.entries(current)) {
		if (held.has(id) || (expandedNow.has(id) && withWorkers.has(id))) next[id] = list;
	}

	return { ...next, ...refreshed };
}

export interface TreeRefreshDeps {
	/** Request counter shared by all refreshes of one client; a refresh whose id is no longer the latest drops its result. */
	seq: { current: number };
	fetchSnapshot(): Promise<TreeSnapshotResult>;
	fetchWorkers(supervisorId: string): Promise<TreeWorkersResult>;
	isExpanded(key: string): boolean;
	currentWorkers(): WorkerLists;
	held(): ReadonlySet<string>;
	apply(directories: TreeDirectoryDto[], refreshed: WorkerLists, expandedNow: string[], held: string[]): void;
}

/** One tree refresh: the snapshot and the expanded supervisors' worker lists, applied together unless a newer refresh superseded it. */
export async function runTreeRefresh(d: TreeRefreshDeps): Promise<void> {
	const id = ++d.seq.current;
	const r = await d.fetchSnapshot();
	if (!r.directories || id !== d.seq.current) return;
	const refreshed = await reloadExpandedWorkers(r.directories, d.currentWorkers(), d.isExpanded, d.fetchWorkers);
	if (id !== d.seq.current) return;
	// The expansion state is read now, not before the awaits: an expand during the refresh keeps its list.
	d.apply(r.directories, refreshed, expandedSupervisorIds(r.directories, d.isExpanded), [...d.held()]);
}

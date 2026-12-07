import type { TreeDirectoryDto, TreeGroupDto, TreeSessionDto, TreeWorkersResult } from '../api/types';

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

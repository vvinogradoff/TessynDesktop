import type { SendNowMode, SessionQueueItemDto, SessionQueueResult, SessionStateDto, SessionStopResult } from '../api/types';

/** How long the Stop notice stays when nothing is sent. */
export const STOP_NOTICE_MS = 10_000;

const counted = (n: number | undefined, one: string, many: string, done: string): string | null => (n ? `${n} ${n === 1 ? one : many} ${done}` : null);

/** FR.12.38: what a Stop did, parts with nothing left out. */
export function stopNoticeText(r: SessionStopResult): string {
	const parts = [
		counted(r.notSent, 'message', 'messages', 'not sent'),
		counted(r.held, 'worker result', 'worker results', 'held'),
		counted(r.workersStopped, 'worker', 'workers', 'stopped'),
	].filter((p): p is string => p !== null);
	return parts.length > 0 ? `Stopped. ${parts.join(', ')}.` : 'Stopped.';
}

/** FR.12.38: Stop is offered while a turn runs or is queued, or while a worker of the session runs. */
export function stopOffered(state: SessionStateDto | undefined, queue: SessionQueueResult | null): boolean {
	if (!state) return false;
	return state.running || (state.runningWorkerCount ?? 0) > 0 || !!queue?.items.some((i) => i.state === 'queued');
}

export function sendNowLabel(mode: SendNowMode): string {
	return mode === 'inject' ? 'Send now (into the running turn)' : 'Send now (stops the running turn)';
}

/** The queued rows in run order and the held ones. */
export function splitQueue(queue: SessionQueueResult | null): { queued: SessionQueueItemDto[]; held: SessionQueueItemDto[] } {
	const items = queue?.items ?? [];
	return { queued: items.filter((i) => i.state === 'queued'), held: items.filter((i) => i.state === 'held') };
}

/** The state of one delivered action (a tap that must reach the server, then the desktop, then Claude Code). */
export type DeliveryPhase = 'idle' | 'sending' | 'accepted' | 'retrying';

export interface DeliveryState {
	phase: DeliveryPhase;
	/** The attempt the server is on (1-based); 0 until the server reports one. */
	attempt: number;
	maxAttempts: number;
}

export const IDLE: DeliveryState = { phase: 'idle', attempt: 0, maxAttempts: 0 };

/** What the server says about a request (the 202 answer, a `request.progress` event, `GET /api/requests/<id>`). */
export interface RequestProgress {
	requestId: string;
	state: 'accepted' | 'forwarding' | 'retrying' | 'done' | 'failed';
	attempt: number;
	maxAttempts: number;
	result?: unknown;
	error?: { code: number; message: string };
}

export type DeliveryEvent =
	| { type: 'start' }
	| { type: 'progress'; progress: RequestProgress }
	| { type: 'finish' };

/**
 * The button's state machine: idle, then sending (disabled before the network call), then accepted (the server has it, the
 * desktop is next), then retrying n/m, then idle again. `done` and `failed` both end in idle: the caller shows the error.
 */
export function reduceDelivery(state: DeliveryState, event: DeliveryEvent): DeliveryState {
	switch (event.type) {
		case 'start':
			return state.phase === 'idle' ? { phase: 'sending', attempt: 0, maxAttempts: 0 } : state;
		case 'finish':
			return IDLE;
		case 'progress': {
			const p = event.progress;
			if (state.phase === 'idle') return state;
			switch (p.state) {
				case 'accepted':
				case 'forwarding':
					// A "forwarding" after a retry only marks the next attempt; the button keeps showing the retry count.
					return state.phase === 'retrying' ? state : { phase: 'accepted', attempt: p.attempt, maxAttempts: p.maxAttempts };
				case 'retrying':
					return { phase: 'retrying', attempt: p.attempt, maxAttempts: p.maxAttempts };
				default:
					return IDLE;
			}
		}
	}
}

/** True while the action may not be started again. */
export function isBusy(state: DeliveryState): boolean {
	return state.phase !== 'idle';
}

/** The text on the button: its own label when idle or sending, then "…" and the retry count while waiting for the desktop. */
export function deliveryLabel(state: DeliveryState, label: string): string {
	switch (state.phase) {
		case 'accepted': return '…';
		case 'retrying': return `Retrying ${state.attempt}/${state.maxAttempts}…`;
		default: return label;
	}
}

/** True for the first move into retrying: the moment for the warning toast. */
export function startsRetrying(before: DeliveryState, after: DeliveryState): boolean {
	return before.phase !== 'retrying' && after.phase === 'retrying';
}

export function isFinal(progress: RequestProgress): boolean {
	return progress.state === 'done' || progress.state === 'failed';
}

/** The warning shown when the desktop could not be reached at once. */
export function retryWarning(state: DeliveryState): string {
	return `Desktop not reachable - retrying (${state.attempt}/${state.maxAttempts})`;
}

/** One delivery key per action, shared by the button that starts it and the `deliver` call behind it. */
export const actionKeys = {
	send: (nodeId: string) => `send:${nodeId}`,
	stop: (nodeId: string) => `stop:${nodeId}`,
	queue: (method: string, nodeId: string, itemId: string) => `${method}:${nodeId}:${itemId}`,
	compact: (nodeId: string) => `compact:${nodeId}`,
	/** One key for every reply of a session: the cards' Reply buttons and "Send answers" share it, so they cannot overlap. */
	reply: (nodeId: string) => `reply:${nodeId}`,
	dismiss: (nodeId: string, itemId: string) => `dismiss:${nodeId}:${itemId}`,
	favorite: (nodeId: string) => `favorite:${nodeId}`,
	streaming: (nodeId: string) => `streaming:${nodeId}`,
	switchProfile: (nodeId: string) => `switch:${nodeId}`,
	createSession: (anchorId: string) => `create:${anchorId}`,
	hideRecent: (nodeId: string) => `hide:${nodeId}`,
};
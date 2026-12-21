import type { SessionQueueItemDto } from '../api/types';
import { actionKeys } from '../lib/delivery';
import { formatSmartTime } from '../lib/format';
import { sendNowLabel, splitQueue } from '../lib/queue';
import { nowMs } from '../state/appState';
import { useApp } from '../state/AppContext';
import { ActionButton } from './ActionButton';

/** The queue strip above the composer (FR.12.40): queued messages in run order, then what a Stop holds. Hidden when empty. */
export function QueueStrip() {
	const { state, actions } = useApp();
	const open = state.session!;
	const { queued, held } = splitQueue(open.queue);
	if (queued.length === 0 && held.length === 0) return null;
	const now = nowMs(state);
	const offline = !state.online;

	const button = (method: string, item: SessionQueueItemDto, label: string, act: (id: string) => Promise<void>) => (
		<ActionButton actionKey={actionKeys.queue(method, open.id, item.id)} label={label} className="btn small" disabled={offline} onClick={() => void act(item.id)} />
	);
	const row = (item: SessionQueueItemDto) => (
		<li key={`${item.state}:${item.id}`} className="queue-row" data-testid="queue-row" data-state={item.state}>
			<div className="queue-meta">
				<span className="queue-source">{item.source}</span>
				<time>{formatSmartTime(item.queuedAtUtc, now)}</time>
			</div>
			<div className="queue-line">{item.firstLine}</div>
			<div className="queue-actions">
				{item.state === 'queued' ? (
					<>
						{button('session.queue.remove', item, 'Remove', actions.removeQueued)}
						{button('session.queue.sendNow', item, sendNowLabel(open.queue!.sendNow), actions.sendQueuedNow)}
					</>
				) : (
					<>
						{button('session.queue.discard', item, 'Discard', actions.discardHeld)}
						{button('session.queue.deliver', item, 'Deliver now', actions.deliverHeld)}
					</>
				)}
			</div>
		</li>
	);

	return (
		<section className="queue-strip" data-testid="queue-strip" aria-label="Queue">
			{queued.length > 0 && <ul className="queue-list">{queued.map(row)}</ul>}
			{held.length > 0 && (
				<>
					<div className="queue-held-head">Held after Stop</div>
					<ul className="queue-list">{held.map(row)}</ul>
				</>
			)}
		</section>
	);
}

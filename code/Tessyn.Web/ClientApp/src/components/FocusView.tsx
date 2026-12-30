import { useEffect, useRef, useState } from 'react';
import type { AttentionAnswer, AttentionItemDto, AttentionKind, ReplyDraftResult } from '../api/types';
import { actionKeys } from '../lib/delivery';
import { APPROVE_ON_PC, elevatedRunOf, isInProgress, outcomeLine, runningItems } from '../lib/elevated';
import { formatSmartTime } from '../lib/format';
import { canReplyCard, fromDaemonDraft, isTicked, needsReadyTick, NOT_READY_TOOLTIP, pruneTicks, READY_LABEL, recommendedValues, restoreValues, sendableCards, setTick, signature, toAnswers } from '../lib/questionnaire';
import type { QuestionnaireDraft, QuestionValue, QuestionValues, ReadyTicks } from '../lib/questionnaire';
import { readJson, readText, removeKey, writeJson, writeText } from '../lib/storage';
import { nowMs } from '../state/appState';
import { useApp } from '../state/AppContext';
import { ActionButton } from './ActionButton';
import { ElevatedFacts, ElevatedRunBody } from './ElevatedRunCard';
import { Markdown } from './Markdown';
import { QuestionnaireView } from './QuestionnaireView';
import { RefList } from './RefList';

const KIND_LABEL: Record<AttentionKind, string> = { critical: 'CRITICAL', ask: 'ASK', todo: 'TODO', alert: 'ALERT', decided: 'DECIDED' };
const DISMISS_LABEL: Record<AttentionKind, string> = { critical: 'Got it', alert: 'Got it', decided: 'Got it', ask: 'Dismiss', todo: 'Dismiss' };

function outcome(i: AttentionItemDto): string {
	const run = elevatedRunOf(i);
	if (run && i.status === 'resolved') return outcomeLine(run) || `Resolved: ${i.resolutionNote ?? ''}`;
	if (i.status === 'answered') return `Answered: ${i.answer ?? ''}`;
	if (i.status === 'resolved') return `Resolved: ${i.resolutionNote ?? ''}`;
	return 'Dismissed';
}

function KindChip({ kind }: { kind: AttentionKind }) {
	return <span className={`chip-kind kind-${kind}`}>{KIND_LABEL[kind]}</span>;
}

interface CardProps {
	item: AttentionItemDto;
	nodeId: string;
	text: string;
	now: number;
	onText: (t: string) => void;
	values?: QuestionValues;
	onQuestion: (number: number, value: QuestionValue) => void;
	onReply: () => void;
	onDismiss: () => void;
	ticks: ReadyTicks;
	onReady: (on: boolean) => void;
}

/** The elevated-run card (FR.23.32), read-only: the facts, the status and "Approve on the PC"; no reply box, no Reply, no Dismiss and no Run/Decline/Stop (those live on the PC). */
function ElevatedOpenCard({ item, nodeId, now }: { item: AttentionItemDto; nodeId: string; now: number }) {
	const run = elevatedRunOf(item)!;
	return (
		<article className={`card kind-border-${item.kind} elevated`} data-testid="focus-card" data-item-id={item.id} data-elevated-run={run.id}>
			<header>
				<KindChip kind={item.kind} />
				<span className="card-id">A{item.number}</span>
				<strong className="card-title">{item.title}</strong>
				<time>{formatSmartTime(item.createdUtc, now)}</time>
			</header>
			<ElevatedRunBody run={run} sessionNodeId={nodeId} now={now} />
		</article>
	);
}

/** A card of the Running group (FR.23.42): the elevated-run facts and status line, a neutral Running chip, "Approve on the PC" and no Stop (stopping stays on the PC). */
function RunningCard({ item, nodeId, now }: { item: AttentionItemDto; nodeId: string; now: number }) {
	const run = elevatedRunOf(item)!;
	return (
		<article className="card kind-border-running elevated" data-testid="running-card" data-item-id={item.id} data-elevated-run={run.id}>
			<header>
				<span className="chip-kind kind-running">RUNNING</span>
				<span className="card-id">A{item.number}</span>
				<strong className="card-title">{item.title}</strong>
				<time>{formatSmartTime(item.createdUtc, now)}</time>
			</header>
			<ElevatedRunBody run={run} sessionNodeId={nodeId} now={now} />
			<div className="elev-note" data-testid="running-approve-note">{APPROVE_ON_PC}</div>
		</article>
	);
}

/**
 * What a button answer does to the reply box. Text that came from a button and is unchanged since is replaced
 * (switching between options); empty text is filled; text the user typed or edited is kept and the answer is appended
 * on a new line. Returns the new text and the button text to remember (null once the box holds the user's own text).
 */
export function applyButtonAnswer(current: string, lastButtonText: string | null, addition: string): { text: string; lastButtonText: string | null } {
	if (!current.trim() || current === lastButtonText) return { text: addition, lastButtonText: addition };
	return { text: `${current.replace(/\s+$/, '')}\n${addition}`, lastButtonText: null };
}

const draftKey = (nodeId: string, itemId: string) => `reply.q.${nodeId}.${itemId}`;
const SAVE_DEBOUNCE_MS = 400;

function OpenCard({ item, nodeId, text, now, values, onText, onQuestion, onReply, onDismiss, ticks, onReady }: CardProps) {
	const lastButtonText = useRef<string | null>(null);
	const pick = (answer: string) => {
		const next = applyButtonAnswer(text, lastButtonText.current, answer);
		lastButtonText.current = next.lastButtonText;
		onText(next.text);
	};
	if (elevatedRunOf(item)) return <ElevatedOpenCard item={item} nodeId={nodeId} now={now} />;
	const questions = item.questions ?? [];
	// A questionnaire can be answered with an empty note (FR.23.35), but only once the User has ticked the card (FR.23.45).
	const gated = needsReadyTick(item);
	// FR.12.40: answers that wait in the queue cannot be given a second time.
	const queued = item.queuedAhead !== undefined;
	const canReply = !queued && canReplyCard(ticks, item, text);
	const replyIfAllowed = () => { if (canReply) onReply(); };
	return (
		<article className={`card kind-border-${item.kind}`} data-testid="focus-card" data-item-id={item.id}>
			<header>
				<KindChip kind={item.kind} />
				<span className="card-id">A{item.number}</span>
				<strong className="card-title">{item.title}</strong>
				<time>{formatSmartTime(item.createdUtc, now)}</time>
			</header>
			{queued && <div className="card-queued" data-testid="card-queued">Queued ({item.queuedAhead} ahead)</div>}
			{item.body && <Markdown text={item.body} className="card-body" />}
			{item.refs && item.refs.length > 0 && <RefList refs={item.refs} />}
			{item.options.length > 0 && (
				<div className="options">
					{item.options.map((o) => <button key={o} type="button" className="btn small" onClick={() => pick(o)}>{o}</button>)}
				</div>
			)}
			{item.recommendation && (
				<button type="button" className="btn small reco" onClick={() => pick(`Accepted your recommendation: ${item.recommendation}`)}>
					Use recommendation: {item.recommendation}
				</button>
			)}
			{questions.length > 0 && values && <QuestionnaireView itemId={item.id} questions={questions} values={values} onChange={onQuestion} onSend={replyIfAllowed} />}
			{questions.length > 0 && <label className="qn-note-label" htmlFor={`${item.id}-note`}>Note (optional)</label>}
			<textarea id={`${item.id}-note`} rows={2} placeholder="Reply..." value={text} onChange={(e) => onText(e.target.value)} aria-label={`Reply to A${item.number}`}
				onKeyDown={(e) => { if (e.key === 'Enter' && (e.ctrlKey || e.metaKey)) { e.preventDefault(); replyIfAllowed(); } }} />
			{gated && (
				<label className="qn-ready">
					<input type="checkbox" checked={isTicked(ticks, item)} disabled={queued} onChange={(e) => onReady(e.target.checked)} />
					{READY_LABEL}
				</label>
			)}
			<div className="card-actions">
				<ActionButton actionKey={actionKeys.reply(nodeId)} label="Reply" className="btn primary" disabled={!canReply} title={gated && !canReply && !queued ? NOT_READY_TOOLTIP : undefined} onClick={onReply} />
				<span className="spacer" />
				<ActionButton actionKey={actionKeys.dismiss(nodeId, item.id)} label={DISMISS_LABEL[item.kind]} className="btn" onClick={onDismiss} />
			</div>
		</article>
	);
}

function ClosedCard({ item, nodeId }: { item: AttentionItemDto; nodeId: string }) {
	const [open, setOpen] = useState(false);
	const run = elevatedRunOf(item);
	return (
		<article className="card closed" onClick={() => setOpen((o) => !o)} data-testid="closed-card">
			<header>
				<KindChip kind={item.kind} />
				<span className="card-id">A{item.number}</span>
				<strong className="card-title">{item.title}</strong>
			</header>
			<div className="outcome">{outcome(item)}</div>
			{open && run && <ElevatedFacts run={run} sessionNodeId={nodeId} />}
			{open && !run && item.body && <Markdown text={item.body} className="card-body" />}
			{item.refs && item.refs.length > 0 && <RefList refs={item.refs} />}
		</article>
	);
}

export function FocusView() {
	const { state, actions } = useApp();
	const open = state.session!;
	const nodeId = open.id;
	const items = open.attention?.items ?? [];
	const [texts, setTexts] = useState<Record<string, string>>({});
	const [showDecisions, setShowDecisions] = useState(false);
	const [showClosed, setShowClosed] = useState(false);
	const [qvals, setQvals] = useState<Record<string, { sig: string; values: QuestionValues }>>({});
	// Never persisted (FR.23.45): every new view of a card starts unticked.
	const [ticks, setTicks] = useState<ReadyTicks>({});
	const saveTimers = useRef<Record<string, ReturnType<typeof setTimeout>>>({});
	const now = nowMs(state);

	// The daemon's reply drafts, for cards without a local one (another browser, or an answer a Stop or Remove handed back). Never stored here: a local draft wins.
	const [remote, setRemote] = useState<Record<string, ReplyDraftResult>>({});
	const remoteOf = (id: string): ReplyDraftResult | undefined => remote[`${nodeId}.${id}`];
	const textOf = (id: string) => texts[id] ?? (readText(`reply.${nodeId}.${id}`) || remoteOf(id)?.text || '');
	const setText = (id: string, v: string) => {
		setTexts((t) => ({ ...t, [id]: v }));
		writeText(`reply.${nodeId}.${id}`, v);
	};

	// Edits and drafts count only for the questions they were made for: a re-post with other questions starts again from the recommendations (FR.23.37).
	const editedValues = (i: AttentionItemDto): QuestionValues | null => (qvals[i.id]?.sig === signature(i) ? qvals[i.id].values : null);
	const storedValues = (i: AttentionItemDto): QuestionValues | null => {
		const draft = readJson<QuestionnaireDraft | null>(draftKey(nodeId, i.id), null);
		return draft?.sig !== undefined && draft.sig !== signature(i) ? null : restoreValues(i.questions ?? [], draft);
	};

	/** Current values of a questionnaire: the in-memory edit, else the stored draft, else the daemon's (each only if it still fits, FR.23.37), else the recommendations. */
	const valuesOf = (i: AttentionItemDto): QuestionValues | undefined => {
		if (!i.questions || i.questions.length === 0) return undefined;
		return editedValues(i) ?? storedValues(i) ?? restoreValues(i.questions, fromDaemonDraft(i.questions, remoteOf(i.id)?.questions)) ?? recommendedValues(i.questions);
	};
	const setQuestion = (i: AttentionItemDto, number: number, value: QuestionValue) => {
		const next = { ...valuesOf(i), [number]: value };
		setQvals((q) => ({ ...q, [i.id]: { sig: signature(i), values: next } }));
		clearTimeout(saveTimers.current[i.id]);
		saveTimers.current[i.id] = setTimeout(() => writeJson(draftKey(nodeId, i.id), { questions: toAnswers(i.questions ?? [], next), sig: signature(i) }), SAVE_DEBOUNCE_MS);
	};
	const dropDraft = (i: AttentionItemDto) => {
		clearTimeout(saveTimers.current[i.id]);
		removeKey(draftKey(nodeId, i.id));
		setQvals((q) => { const { [i.id]: _gone, ...rest } = q; return rest; });
	};
	const answerOf = (i: AttentionItemDto): AttentionAnswer => {
		const answer: AttentionAnswer = { itemId: i.id, text: textOf(i.id).trim() };
		if (i.questions && i.questions.length > 0) answer.questions = toAnswers(i.questions, valuesOf(i) ?? {});
		return answer;
	};
	const send = async (list: AttentionItemDto[]) => {
		const done = await actions.replyAttention(list.map(answerOf));
		if (!done) return;
		list.filter((i) => done.includes(i.id)).forEach(dropDraft);
		setRemote((r) => Object.fromEntries(Object.entries(r).filter(([key]) => !done.some((id) => key === `${nodeId}.${id}`))));
	};

	const running = runningItems(items);
	const openItems = items.filter((i) => i.status === 'open' && !isInProgress(i));
	const actionable = openItems.filter((i) => i.kind !== 'decided');
	const decisions = openItems.filter((i) => i.kind === 'decided');
	const closed = items.filter((i) => i.status !== 'open');
	const sendable = sendableCards(ticks, openItems, textOf).filter((i) => i.queuedAhead === undefined);
	const closedKey = items.filter((i) => i.status !== 'open').map((i) => i.id).join('|');

	// The drafts are deleted when the item closes (FR.23.37); a queued answer keeps them until then, because a Stop or Remove reopens it.
	// Pending debounced saves still fire after unmount, so a last edit is kept.
	useEffect(() => {
		for (const id of closedKey.split('|').filter(Boolean)) {
			removeKey(draftKey(nodeId, id));
			removeKey(`reply.${nodeId}.${id}`);
		}
	}, [closedKey, nodeId]);

	// Read on every new list: an item that reopens has a new draft. A queued card is read once its answer is dropped.
	useEffect(() => {
		let stale = false;
		for (const i of items) {
			if (i.status !== 'open' || i.queuedAhead !== undefined || elevatedRunOf(i)) continue;
			const hasText = texts[i.id] !== undefined || readText(`reply.${nodeId}.${i.id}`) !== '';
			const hasValues = !i.questions?.length || editedValues(i) !== null || storedValues(i) !== null;
			if (hasText && hasValues) continue;
			void actions.replyDraft(i.id).then((draft) => {
				if (stale || !draft) return;
				const key = `${nodeId}.${i.id}`;
				setRemote((r) => ({ ...r, [key]: draft }));
				// Answers that change under a ticked card must be confirmed again (FR.23.45).
				const before = remoteOf(i.id);
				if (!hasValues && before?.revision !== draft.revision && (draft.questions || before?.questions)) setTicks((t) => setTick(t, i, false));
			});
		}
		return () => { stale = true; };
	}, [nodeId, open.attention]);

	useEffect(() => setTicks({}), [nodeId]);
	useEffect(() => setTicks((t) => pruneTicks(t, openItems)));

	if (!open.attention) return <div className="focus"><div className="empty">Loading…</div></div>;

	const card = (i: AttentionItemDto) => (
		<OpenCard key={i.id} item={i} nodeId={nodeId} text={textOf(i.id)} now={now} onText={(v) => setText(i.id, v)}
			values={valuesOf(i)} onQuestion={(n, v) => setQuestion(i, n, v)} onReply={() => void send([i])} onDismiss={() => void actions.dismissAttention(i.id)}
			ticks={ticks} onReady={(on) => setTicks((t) => setTick(t, i, on))} />
	);

	return (
		<div className="focus" data-testid="focus">
			{running.length > 0 && (
				<section className="running-group" data-testid="running-group" aria-label="Running">
					<h2 className="group-header" data-testid="running-header">Running ({running.length})</h2>
					{running.map((i) => <RunningCard key={i.id} item={i} nodeId={nodeId} now={now} />)}
				</section>
			)}
			{items.length === 0 && <div className="empty">Nothing needs your attention in this session.</div>}
			{items.length > 0 && actionable.length === 0 && decisions.length === 0 && <div className="empty">Nothing needs your attention in this session.</div>}
			{actionable.map(card)}
			{decisions.length > 0 && (
				<>
					<button type="button" className="expander" aria-expanded={showDecisions} onClick={() => setShowDecisions((v) => !v)}>
						{showDecisions ? '⌄' : '›'} Decisions ({decisions.length})
					</button>
					{showDecisions && decisions.map(card)}
				</>
			)}
			{closed.length > 0 && (
				<>
					<button type="button" className="expander" aria-expanded={showClosed} onClick={() => setShowClosed((v) => !v)}>
						{showClosed ? '⌄' : '›'} Closed ({closed.length})
					</button>
					{showClosed && closed.map((i) => <ClosedCard key={i.id} item={i} nodeId={nodeId} />)}
				</>
			)}
			<div className="send-all">
				<ActionButton actionKey={actionKeys.reply(nodeId)} label={`Send answers (${sendable.length})`} disabled={sendable.length === 0} className="btn primary" onClick={() => void send(sendable)} />
			</div>
		</div>
	);
}

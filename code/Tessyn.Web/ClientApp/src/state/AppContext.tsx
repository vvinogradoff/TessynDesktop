import { createContext, useCallback, useContext, useEffect, useMemo, useReducer, useRef } from 'react';
import type { ReactNode } from 'react';
import { EventStream } from '../api/events';
import { BusyError, deliver, setDeliveryWarning } from '../api/delivery';
import { getTransport, RpcError, rpc, setUnauthorizedHandler } from '../api/rpc';
import type { AccountResponse } from '../api/accounts';
import { getPushBackend } from '../api/push';
import { claimStorage, forgetStorage, OWNER_KEY, ownerOf } from '../lib/accountStorage';
import { clearNotificationsAndBadge } from '../lib/badge';
import { navigate } from '../lib/navigate';
import { landingAfterSignIn, parseRoute } from '../lib/routes';
import type {
	AttentionAnswer, AttentionChangedParams, AttentionListResult, AttentionReplyResult, ReplyDraftResult, CatalogResult, CreateSessionResult,
	EventFrame, HelloResult, LinkStatusParams, SessionAppendedParams, SessionChangedParams, SessionDetailDto,
	AttentionEntryRefDto, AttentionFileRefDto, FilePreviewResult,
	SessionEntriesResult, SessionEntryDto, SessionSendResult, SessionStopResult, SwitchProfileResult,
	SessionQueueChangedParams, SessionQueueDeliverResult, SessionQueueDiscardResult, SessionQueueRemoveResult, SessionQueueResult, SessionQueueSendNowResult, TreeSnapshotResult, TreeWorkersResult, TurnCompletedParams, TurnOptions,
} from '../api/types';
import { actionKeys } from '../lib/delivery';
import { STOP_NOTICE_MS, stopNoticeText } from '../lib/queue';
import { effectiveChoice } from '../lib/engines';
import { anchorEntryId, emptyTranscript, indexOfEntryId, planAppended, staleAnchor } from '../lib/transcript';
import { keepNavTarget, takeNavTarget, topFrame } from '../lib/navStack';
import { focusParam, isOpenFocusMessage } from '../lib/push';
import type { NavFrame } from '../lib/navStack';
import { clearDrafts, readJson, removeKey, writeJson } from '../lib/storage';
import { initialState, reduce } from './appState';
import type { AppState, PanelTab, SessionTab, TurnSettings } from './appState';
import { probeViewport, publishEvent, requestComposerFocus } from './bus';
import { runTreeRefresh } from '../lib/treeWorkers';
import { isExpanded, setExpanded } from './expansion';

const PAGE = 50;
const FETCH_LIMIT = 200;
const PENDING_DROP_MS = 30_000;
const DEBOUNCE_TREE_MS = 150;
const HASH_PREFIX = '#/s/';
/** Entries per window around a referenced entry. */
const AROUND = 40;

/** A jump/back that crosses to another session: consumed by loadSession once that session opens. */
interface NavTarget { at: number; nodeId: string; tab: SessionTab; entryId?: string; offset?: number; length?: number; mark: boolean }

export interface Actions {
	login(email: string, password: string): Promise<void>;
	logout(): Promise<void>;
	/** Asks the server again who is signed in (a new password ends the sign-in; an administrator can lose the flag). */
	recheckAccount(): Promise<void>;
	/** After the account was deleted: nothing of it stays in the browser or in memory. */
	accountDeleted(): void;
	openSession(id: string): void;
	closeSession(): void;
	setPanel(open: boolean): void;
	setPanelTab(tab: PanelTab): void;
	refreshTree(): Promise<void>;
	loadWorkers(supervisorId: string): Promise<void>;
	/** The supervisors whose loaded worker lists the search projection shows (kept across tree refreshes). */
	holdWorkers(supervisorIds: string[]): void;
	resync(): Promise<void>;
	send(text: string): Promise<boolean>;
	stop(): Promise<void>;
	/** FR.12.40: the actions of the queue strip rows. */
	removeQueued(itemId: string): Promise<void>;
	sendQueuedNow(itemId: string): Promise<void>;
	deliverHeld(itemId: string): Promise<void>;
	discardHeld(itemId: string): Promise<void>;
	/** True when the desktop took the compaction (the error is a toast). */
	compact(): Promise<boolean>;
	loadEarlier(): Promise<void>;
	loadFullEntry(entry: SessionEntryDto): Promise<void>;
	/** Loads the entries after the loaded window while it is an anchored window around a referenced entry. */
	loadLater(): Promise<void>;
	/** Leaves an anchored window and shows the latest entries. */
	jumpToLatest(): Promise<void>;
	/** Focus entry ref: opens that session centred on the entry (pushes a Back frame). */
	jumpToEntry(ref: AttentionEntryRefDto): Promise<void>;
	/** Pops the Back stack and returns to the previous place. */
	goBack(): Promise<void>;
	/** Focus file ref: opens the preview sheet. */
	openFileRef(ref: AttentionFileRefDto): void;
	/** Local path chip in an assistant entry: file.preview, then the preview sheet. */
	previewLocalPath(entryId: string, path: string): Promise<void>;
	closePreview(): void;
	setSessionTab(tab: SessionTab): void;
	refreshAttention(): Promise<void>;
	/** Null when the call failed; else the item ids whose drafts can go (not the queued ones, a Stop or Remove reopens those). */
	replyAttention(answers: AttentionAnswer[]): Promise<string[] | null>;
	dismissAttention(itemId: string): Promise<void>;
	/** The daemon's reply draft of an open Focus item (FR.23.19), or null when it cannot be read. */
	replyDraft(itemId: string): Promise<ReplyDraftResult | null>;
	setFavorite(value: boolean): Promise<void>;
	setStreaming(enabled: boolean, force?: boolean): Promise<boolean>;
	/** ISSUE.013: moves the open session (and, when asked, its workers) to another profile; the error text is shown by the caller. */
	switchProfile(profileId: string, includeDescendants: boolean): Promise<SwitchProfileOutcome>;
	setTurnSettings(patch: Partial<TurnSettings>): void;
	createSession(anchorId: string, name: string): Promise<boolean>;
	hideRecent(id: string): Promise<void>;
	toast(text: string, kind?: 'error' | 'info' | 'warning'): void;
	dispatch: React.Dispatch<import('./appState').Action>;
}

/** The answer of a profile switch: the daemon's result, or the reason it failed. */
export interface SwitchProfileOutcome { result?: SwitchProfileResult; error?: string }

interface Ctx { state: AppState; actions: Actions }
const AppCtx = createContext<Ctx | null>(null);

export function useApp(): Ctx {
	const c = useContext(AppCtx);
	if (!c) throw new Error('AppProvider missing');
	return c;
}

function hashSessionId(): string | null {
	const h = window.location.hash;
	return h.startsWith(HASH_PREFIX) ? decodeURIComponent(h.slice(HASH_PREFIX.length)) || null : null;
}

let toastSeq = 1;
let pendingSeq = 1;
let noticeSeq = 1;

export function AppProvider({ children }: { children: ReactNode }) {
	const [state, dispatch] = useReducer(reduce, undefined, () => initialState(readJson<PanelTab>('panelTab', 'tree')));
	const stateRef = useRef(state);
	stateRef.current = state;
	const streamRef = useRef<EventStream | null>(null);
	const treeTimer = useRef<number | undefined>(undefined);
	const refreshSeq = useRef(0);
	/** Supervisors whose worker lists the tree search projection uses; a refresh keeps them. */
	const heldWorkers = useRef<ReadonlySet<string>>(new Set());
	const fetchingAfter = useRef<{ running: boolean; dirty: boolean }>({ running: false, dirty: false });
	const navTarget = useRef<NavTarget | null>(null);
	const focusSeq = useRef(1);
	const queueSeq = useRef(0);

	const toast = useCallback((text: string, kind: 'error' | 'info' | 'warning' = 'error') => {
		const id = toastSeq++;
		dispatch({ type: 'toast', toast: { id, text, kind } });
		window.setTimeout(() => dispatch({ type: 'toastDismiss', id }), 5000);
	}, []);

	const fail = useCallback((e: unknown) => {
		if (e instanceof BusyError || (e instanceof RpcError && e.code === 401)) return;
		toast(e instanceof Error ? e.message : String(e));
	}, [toast]);

	// The first retry of a delivered action is told as a warning (the button shows the count).
	useEffect(() => { setDeliveryWarning((text) => toast(text, 'warning')); return () => setDeliveryWarning(() => {}); }, [toast]);

	const openId = () => stateRef.current.session?.id ?? null;

	// ---- loading ---------------------------------------------------------------------------------------------
	const refreshTree = useCallback(async () => {
		try {
			// FR.15.24: a moved session changes the worker lists too, so the refresh reloads the expanded ones with the snapshot.
			await runTreeRefresh({
				seq: refreshSeq,
				fetchSnapshot: () => rpc<TreeSnapshotResult>('tree.snapshot', {}),
				fetchWorkers: (supervisorId) => rpc<TreeWorkersResult>('tree.workers', { supervisorId }),
				isExpanded: (k) => isExpanded(k, false),
				currentWorkers: () => stateRef.current.workers,
				held: () => heldWorkers.current,
				apply: (directories, refreshed, expandedNow, held) => dispatch({ type: 'treeSync', directories, refreshed, expandedNow, held }),
			});
		} catch (e) { fail(e); }
	}, [fail]);

	const holdWorkers = useCallback((ids: string[]) => { heldWorkers.current = new Set(ids); }, []);

	const loadWorkers = useCallback(async (supervisorId: string) => {
		try {
			const r = await rpc<TreeWorkersResult>('tree.workers', { supervisorId });
			dispatch({ type: 'workers', supervisorId, workers: r.workers });
		} catch (e) { fail(e); }
	}, [fail]);

	const fetchAttention = useCallback(async (nodeId: string) => {
		try {
			const r = await rpc<AttentionListResult>('attention.list', { nodeId });
			dispatch({ type: 'attention', result: r });
			return r;
		} catch (e) { fail(e); return null; }
	}, [fail]);

	/** FR.12.40: reads the queue of the open session; only the answer of the latest read counts. */
	const fetchQueue = useCallback(async (nodeId: string) => {
		const seq = ++queueSeq.current;
		try {
			const r = await rpc<SessionQueueResult>('session.queue.get', { nodeId });
			if (seq === queueSeq.current) dispatch({ type: 'queue', result: r });
		} catch {
			// Offline, or a daemon without the queue: no strip, and the next event or resync reads again.
		}
	}, []);

	const reloadEntries = useCallback(async (nodeId: string) => {
		const r = await rpc<SessionEntriesResult>('session.entries', { nodeId, limit: PAGE });
		dispatch({ type: 'transcriptReplace', result: r });
		return r;
	}, []);

	const fetchAfter = useCallback(async (nodeId: string) => {
		const flag = fetchingAfter.current;
		if (flag.running) { flag.dirty = true; return; }
		flag.running = true;
		try {
			do {
				flag.dirty = false;
				if (openId() !== nodeId) return;
				const t = stateRef.current.session!.transcript;
				if (t.anchored) return; // a window around a referenced entry: do not drag in everything up to the live end
				if (!t.loaded || t.entries.length === 0) { await reloadEntries(nodeId); continue; }
				const afterIndex = t.entries[t.entries.length - 1].index;
				const r = await rpc<SessionEntriesResult>('session.entries', { nodeId, afterIndex, limit: FETCH_LIMIT });
				if (openId() !== nodeId) return;
				if (r.epoch !== t.epoch) { await reloadEntries(nodeId); continue; }
				dispatch({ type: 'transcriptAppend', result: r });
				if (r.entries.length >= FETCH_LIMIT) flag.dirty = true;
			} while (flag.dirty);
		} catch (e) { fail(e); } finally { flag.running = false; }
	}, [fail, reloadEntries]);

	/** Page of entries centred on `entryId`; falls back to the latest page when that entry is gone. Returns whether the window was found. */
	const entriesAround = useCallback(async (nodeId: string, entryId: string): Promise<{ result: SessionEntriesResult; found: boolean }> => {
		try {
			const result = await rpc<SessionEntriesResult>('session.entries', { nodeId, aroundEntryId: entryId, limit: AROUND });
			return { result, found: indexOfEntryId(result.entries, entryId) >= 0 };
		} catch (e) {
			if (e instanceof RpcError && e.code === 401) throw e;
			return { result: await rpc<SessionEntriesResult>('session.entries', { nodeId, limit: PAGE }), found: false };
		}
	}, []);

	const loadAround = useCallback(async (nodeId: string, t: { entryId: string; offset?: number; length?: number; mark: boolean }) => {
		try {
			const { result, found } = await entriesAround(nodeId, t.entryId);
			if (openId() !== nodeId) return;
			if (found) dispatch({ type: 'transcriptAround', result, focus: { ...t, token: focusSeq.current++ } });
			else {
				dispatch({ type: 'transcriptReplace', result });
				toast('That part of the output is no longer available', 'info');
			}
		} catch (e) { fail(e); }
	}, [entriesAround, fail, toast]);

	/** An anchored window kept an old epoch through a disconnect: show the same place again, or the latest page when it is gone. */
	const reanchor = useCallback(async (nodeId: string) => {
		const sess = stateRef.current.session;
		const focus = sess?.focusEntry ?? null;
		const entryId = anchorEntryId(sess?.transcript ?? emptyTranscript, focus?.entryId);
		if (!entryId) { await reloadEntries(nodeId); return; }
		const { result, found } = await entriesAround(nodeId, entryId);
		if (openId() !== nodeId) return;
		if (found) dispatch({ type: 'transcriptAround', result, focus: focus ? { ...focus, token: focusSeq.current++ } : null });
		else {
			dispatch({ type: 'transcriptReplace', result });
			toast('The part of the output you were reading is no longer available; showing the latest', 'info');
		}
	}, [entriesAround, reloadEntries, toast]);

	const loadSession = useCallback(async (id: string) => {
		dispatch({ type: 'openStart', id });
		const nav = takeNavTarget(navTarget.current, id, Date.now());
		navTarget.current = null;
		void fetchQueue(id);
		try {
			const [detail, around] = await Promise.all([
				rpc<SessionDetailDto>('session.get', { nodeId: id }),
				nav?.entryId
					? entriesAround(id, nav.entryId)
					: rpc<SessionEntriesResult>('session.entries', { nodeId: id, limit: PAGE }).then((result) => ({ result, found: false })),
			]);
			if (openId() !== id) return;
			dispatch({ type: 'detail', id, detail });
			if (nav?.entryId && around.found) {
				dispatch({ type: 'transcriptAround', result: around.result, focus: { entryId: nav.entryId, offset: nav.offset, length: nav.length, mark: nav.mark, token: focusSeq.current++ } });
			} else {
				dispatch({ type: 'transcriptReplace', result: around.result });
				if (nav?.entryId) toast('That part of the output is no longer available', 'info');
			}
			if (nav?.tab === 'focus') { dispatch({ type: 'sessionTab', tab: 'focus' }); void fetchAttention(id); }
		} catch (e) {
			if (openId() === id) dispatch({ type: 'openError', id, message: e instanceof Error ? e.message : String(e) });
			fail(e);
		}
	}, [entriesAround, fail, fetchAttention, fetchQueue, toast]);

	const resync = useCallback(async () => {
		try {
			const hello = await rpc<HelloResult>('client.hello', {});
			dispatch({ type: 'hello', hello });
		} catch { /* ignore, offline */ }
		// FR.33.2: the GPT models appear once ChatGPT is signed in on the desktop, so the pickers' catalog is refetched too.
		void rpc<CatalogResult>('catalog.get', {}).then((c) => dispatch({ type: 'catalog', catalog: c })).catch(() => {});
		await refreshTree();
		const id = openId();
		if (id) {
			try {
				const detail = await rpc<SessionDetailDto>('session.get', { nodeId: id });
				if (openId() === id) {
					dispatch({ type: 'detail', id, detail });
					dispatch({ type: 'sessionChanged', state: detail.state });
					const t = stateRef.current.session?.transcript;
					if (t && staleAnchor(t, detail.epoch)) await reanchor(id); // compaction or reset while offline: the old window is out of date
					else if (t?.anchored) { /* keep the reading position; "Jump to latest" leaves it */ }
					else if (!t || !t.loaded || t.epoch !== detail.epoch) await reloadEntries(id);
					else await fetchAfter(id);
					await fetchAttention(id);
					await fetchQueue(id);
				}
			} catch (e) { fail(e); }
		}
		dispatch({ type: 'bumpLists' });
		publishEvent({ method: 'resync' });
	}, [fail, fetchAfter, fetchAttention, fetchQueue, reanchor, refreshTree, reloadEntries]);

	// ---- events ----------------------------------------------------------------------------------------------
	const onEvent = useCallback((frame: EventFrame) => {
		const p = (frame.params ?? {}) as Record<string, unknown>;
		switch (frame.method) {
			case 'link.status': {
				const { online } = p as unknown as LinkStatusParams;
				const was = stateRef.current.online;
				dispatch({ type: 'online', online });
				if (online && !was) void resync();
				break;
			}
			case 'tree.changed':
				window.clearTimeout(treeTimer.current);
				treeTimer.current = window.setTimeout(() => void refreshTree(), DEBOUNCE_TREE_MS);
				break;
			case 'session.changed':
				dispatch({ type: 'sessionChanged', state: (p as unknown as SessionChangedParams).state });
				break;
			case 'session.appended':
			case 'session.reset': {
				const { nodeId, epoch } = p as unknown as SessionAppendedParams;
				const s = stateRef.current.session;
				const plan = s ? planAppended(s.transcript, s.id, nodeId, epoch) : 'ignore';
				if (frame.method === 'session.reset' && plan !== 'ignore') void reloadEntries(nodeId).catch(fail);
				else if (plan === 'reload') void (s?.transcript.anchored ? reanchor(nodeId) : reloadEntries(nodeId)).catch(fail);
				else if (plan === 'fetchAfter') void fetchAfter(nodeId);
				break;
			}
			case 'turn.completed': {
				const { nodeId, error } = p as unknown as TurnCompletedParams;
				if (openId() === nodeId) {
					void fetchAfter(nodeId);
					if (error) toast(error);
					const now = Date.now();
					for (const m of stateRef.current.session?.pending ?? []) {
						if (!m.queued && now - m.createdAt > PENDING_DROP_MS) dispatch({ type: 'pendingRemove', nodeId, id: m.id });
					}
				}
				break;
			}
			case 'session.queue.changed': {
				const { nodeId } = p as unknown as SessionQueueChangedParams;
				if (openId() === nodeId) void fetchQueue(nodeId);
				break;
			}
			case 'attention.changed': {
				const { nodeId, summary } = p as unknown as AttentionChangedParams;
				dispatch({ type: 'attentionSummary', nodeId, summary });
				const s = stateRef.current.session;
				if (s && s.id === nodeId && s.tab === 'focus') void fetchAttention(nodeId);
				break;
			}
			case 'tags.changed': {
				const nodeId = p.nodeId as string | undefined;
				const id = openId();
				if (id && (!nodeId || nodeId === id)) {
					void rpc<SessionDetailDto>('session.get', { nodeId: id }).then((d) => {
						if (openId() === id) dispatch({ type: 'detail', id, detail: d });
					}).catch(() => {});
				}
				break;
			}
		}
		publishEvent(frame);
	}, [fail, fetchAfter, fetchAttention, fetchQueue, reanchor, refreshTree, reloadEntries, resync, toast]);

	// ---- lifecycle -------------------------------------------------------------------------------------------
	const syncFromHash = useCallback(() => {
		// Account pages lie over the app: the open session stays as it was.
		const page = parseRoute(window.location.hash).page;
		if (page !== 'home' && page !== 'session') return;
		const id = hashSessionId();
		const cur = openId();
		// A hash change that is not one of our own jumps (browser back, a link) starts a fresh navigation history.
		if (navTarget.current && !keepNavTarget(navTarget.current, id, Date.now())) navTarget.current = null; // stale or meant for another session
		if (id && id !== cur && !navTarget.current) dispatch({ type: 'navClear' });
		if (id && id !== cur) void loadSession(id);
		else if (!id && cur) dispatch({ type: 'close' });
	}, [loadSession]);

	const startSession = useCallback(async () => {
		try {
			const hello = await rpc<HelloResult>('client.hello', {});
			dispatch({ type: 'hello', hello });
		} catch { /* ignore */ }
		void rpc<CatalogResult>('catalog.get', {}).then((c) => dispatch({ type: 'catalog', catalog: c })).catch(() => {});
		void refreshTree();
		// Quietly: without it the menu says "on" and nothing arrives.
		void getPushBackend().resend().catch(() => {});
		streamRef.current?.stop();
		const stream = new EventStream({ onEvent, onResync: () => void resync() });
		streamRef.current = stream;
		stream.start();
		// A notification click that had to start the app: the URL names the session, and the Focus tab is where the item is.
		const focusId = focusParam(window.location.search);
		if (focusId) {
			if (hashSessionId() === focusId) navTarget.current = { nodeId: focusId, tab: 'focus', mark: false, at: Date.now() };
			window.history.replaceState(null, '', window.location.pathname + window.location.hash);
		}
		syncFromHash();
	}, [onEvent, refreshTree, resync, syncFromHash]);

	const stopSession = useCallback(() => {
		streamRef.current?.stop();
		streamRef.current = null;
	}, []);

	/** A sign-in that just happened, or one found at start. False when the page reloads because another account was here before. */
	const enter = useCallback((account: AccountResponse): boolean => {
		const switched = claimStorage(account.email);
		// A session in the address belongs to whoever was here before.
		if (switched && parseRoute(window.location.hash).page === 'session') navigate('', true);
		const landing = landingAfterSignIn(parseRoute(window.location.hash), account.hasLinkToken);
		if (landing !== null) navigate(landing, true);
		if (switched) {
			window.location.reload();
			return false;
		}
		dispatch({ type: 'auth', auth: 'in', account });
		return true;
	}, []);

	/** The server says nobody is signed in any more. */
	const signedOut = useCallback(() => {
		stopSession();
		dispatch({ type: 'close' });
		dispatch({ type: 'auth', auth: 'out' });
		void clearNotificationsAndBadge();
		if (parseRoute(window.location.hash).page === 'home') navigate('#/login', true);
	}, [stopSession]);

	// Another tab signed in as somebody else: what this one holds belongs to the previous account.
	useEffect(() => {
		const onStorage = (e: StorageEvent) => {
			const account = stateRef.current.account;
			if (e.key === OWNER_KEY && e.newValue && account && e.newValue !== ownerOf(account.email)) window.location.reload();
		};
		window.addEventListener('storage', onStorage);
		return () => window.removeEventListener('storage', onStorage);
	}, []);

	useEffect(() => {
		setUnauthorizedHandler(signedOut);
		let cancelled = false;
		void getTransport().me().then((me) => {
			if (cancelled) return;
			if (me) {
				if (enter(me)) void startSession();
			} else dispatch({ type: 'auth', auth: 'out' });
		}).catch(() => { if (!cancelled) dispatch({ type: 'auth', auth: 'out' }); });
		const onHash = () => { if (stateRef.current.auth === 'in') syncFromHash(); };
		window.addEventListener('hashchange', onHash);
		return () => { cancelled = true; window.removeEventListener('hashchange', onHash); stopSession(); };
		// eslint-disable-next-line react-hooks/exhaustive-deps
	}, []);

	useEffect(() => { writeJson('panelTab', state.panelTab); }, [state.panelTab]);

	// ---- actions ---------------------------------------------------------------------------------------------
	/** FR.25.24: every send carries the choice, adjusted to the model's engine (FR.33.3, FR.33.5). */
	const turnOpts = (): TurnOptions => {
		const cur = stateRef.current;
		const t = cur.session?.settings;
		if (!t) return {};
		const c = effectiveChoice(cur.catalog, t, cur.session?.detail?.state.engine);
		return c.profileId === undefined ? { modelId: c.modelId, effort: c.effort } : { modelId: c.modelId, effort: c.effort, profileId: c.profileId };
	};

	/** The place the user is leaving, for the Back stack. */
	const captureFrame = useCallback((): NavFrame | null => {
		const s = stateRef.current.session;
		if (!s) return null;
		let anchorEntryId: string | undefined;
		const vp = s.tab === 'session' ? probeViewport() : null;
		if (vp && !vp.atBottom && vp.firstVisibleEntryId) anchorEntryId = vp.firstVisibleEntryId;
		else if (s.transcript.anchored && s.transcript.entries.length > 0) anchorEntryId = s.transcript.entries[Math.floor(s.transcript.entries.length / 2)].entryId;
		return { nodeId: s.id, title: s.detail?.name ?? 'previous session', tab: s.tab, anchorEntryId };
	}, []);

	/** Opens `t.nodeId` on the right tab and (optionally) centred on an entry. Crossing sessions goes through the URL hash. */
	const goTo = useCallback((t: Omit<NavTarget, 'at'>) => {
		if (openId() === t.nodeId) {
			if (hashSessionId() !== t.nodeId) navigate(HASH_PREFIX + encodeURIComponent(t.nodeId));
			dispatch({ type: 'sessionTab', tab: t.tab });
			if (t.tab === 'focus') void fetchAttention(t.nodeId);
			if (t.entryId) void loadAround(t.nodeId, { entryId: t.entryId, offset: t.offset, length: t.length, mark: t.mark });
			else if (stateRef.current.session?.transcript.anchored) void reloadEntries(t.nodeId).catch(fail);
			return;
		}
		navTarget.current = { ...t, at: Date.now() };
		// Same hash already (a load of that session is in flight): no hashchange will fire, so load directly.
		if (hashSessionId() === t.nodeId) void loadSession(t.nodeId);
		else window.location.hash = HASH_PREFIX + encodeURIComponent(t.nodeId);
	}, [fail, fetchAttention, loadAround, loadSession, reloadEntries]);

	// A tap on a push notification while the app is already open: the service worker posts the session to show on its Focus tab.
	useEffect(() => {
		if (!('serviceWorker' in navigator)) return;
		const onMessage = (e: MessageEvent) => {
			if (stateRef.current.auth === 'in' && isOpenFocusMessage(e.data)) goTo({ nodeId: e.data.nodeId, tab: 'focus', mark: false });
		};
		navigator.serviceWorker.addEventListener('message', onMessage);
		return () => navigator.serviceWorker.removeEventListener('message', onMessage);
	}, [goTo]);

	/** One queue strip action: delivered like every mutation, then the queue is read again (its event does the same). */
	const queueAction = useCallback(async <T,>(method: string, itemId: string, refused: (r: T) => string | null) => {
		const id = openId();
		if (!id) return;
		try {
			const r = await deliver<T>(actionKeys.queue(method, id, itemId), method, { nodeId: id, itemId });
			const why = refused(r);
			if (why) toast(why, 'info');
		} catch (e) { fail(e); }
		await fetchQueue(id);
	}, [fail, fetchQueue, toast]);

	const actions = useMemo<Actions>(() => ({
		dispatch,
		toast,
		async login(email, password) {
			const account = await getTransport().login(email, password);
			if (enter(account)) await startSession();
		},
		async logout() {
			try {
				await getTransport().logout();
			} catch (err) {
				// The server still considers us logged in: stay signed in so the user knows.
				toast(err instanceof Error ? err.message : 'Log out failed', 'error');
				return;
			}
			clearDrafts();
			stopSession();
			dispatch({ type: 'close' });
			dispatch({ type: 'auth', auth: 'out' });
			navigate('#/login', true);
			await clearNotificationsAndBadge();
		},
		async recheckAccount() {
			try {
				const me = await getTransport().me();
				if (me) dispatch({ type: 'auth', auth: 'in', account: me });
				else if (stateRef.current.auth === 'in') signedOut();
			} catch { /* offline: keep what is known */ }
		},
		accountDeleted() {
			stopSession();
			forgetStorage();
			void clearNotificationsAndBadge().finally(() => {
				navigate('', true);
				window.location.reload();
			});
		},
		openSession(id) {
			dispatch({ type: 'navClear' });
			if (hashSessionId() === id) {
				if (openId() !== id) void loadSession(id);
				else dispatch({ type: 'panel', open: false });
				return;
			}
			window.location.hash = HASH_PREFIX + encodeURIComponent(id);
		},
		closeSession() { window.location.hash = ''; },
		setPanel: (open) => dispatch({ type: 'panel', open }),
		setPanelTab: (tab) => dispatch({ type: 'panelTab', tab }),
		refreshTree,
		loadWorkers,
		holdWorkers,
		resync,
		async send(text) {
			const s = stateRef.current.session;
			if (!s) return false;
			let entries = s.transcript.entries;
			if (s.transcript.anchored) {
				// Sending from a window around a referenced entry: go back to the latest entries so the message shows up there.
				try { entries = (await reloadEntries(s.id)).entries; } catch (e) { fail(e); return false; }
			}
			const last = entries.length > 0 ? entries[entries.length - 1].index : -1;
			const id = `p${pendingSeq++}`;
			dispatch({ type: 'stopNoticeClear', nodeId: s.id });
			dispatch({ type: 'pendingAdd', nodeId: s.id, msg: { id, text, queued: false, baseIndex: last, createdAt: Date.now() } });
			try {
				const r = await deliver<SessionSendResult>(actionKeys.send(s.id), 'session.send', { nodeId: s.id, text, ...turnOpts() });
				if (r.queued) dispatch({ type: 'pendingQueued', nodeId: s.id, id });
				return true;
			} catch (e) {
				dispatch({ type: 'pendingRemove', nodeId: s.id, id });
				fail(e);
				return false;
			}
		},
		async stop() {
			const id = openId();
			if (!id) return;
			const before = Date.now();
			try {
				const r = await deliver<SessionStopResult>(actionKeys.stop(id), 'session.stop', { nodeId: id });
				const token = noticeSeq++;
				dispatch({ type: 'stopNotice', nodeId: id, notice: { token, text: stopNoticeText(r) } });
				window.setTimeout(() => dispatch({ type: 'stopNoticeClear', nodeId: id, token }), STOP_NOTICE_MS);
				// What the Stop ended must not stay as a "sending" bubble; what did reach the transcript is fetched first.
				await fetchAfter(id);
				dispatch({ type: 'pendingDropBefore', nodeId: id, before });
				await fetchQueue(id);
			} catch (e) { fail(e); }
		},
		removeQueued: (itemId) => queueAction<SessionQueueRemoveResult>('session.queue.remove', itemId, (r) => (r.removed ? null : 'That message is no longer queued')),
		sendQueuedNow: (itemId) => queueAction<SessionQueueSendNowResult>('session.queue.sendNow', itemId, (r) => (r.outcome === 'notFound' ? 'That message is no longer queued' : null)),
		deliverHeld: (itemId) => queueAction<SessionQueueDeliverResult>('session.queue.deliver', itemId, (r) => (r.released ? null : 'That item is no longer held')),
		discardHeld: (itemId) => queueAction<SessionQueueDiscardResult>('session.queue.discard', itemId, (r) => (r.discarded ? null : 'That item is no longer held')),
		async compact() {
			const id = openId();
			if (!id) return false;
			try {
				await deliver(actionKeys.compact(id), 'session.compact', { nodeId: id, ...turnOpts() });
				toast('Compacting the session…', 'info');
				return true;
			} catch (e) { fail(e); return false; }
		},
		async loadEarlier() {
			const s = stateRef.current.session;
			if (!s || s.transcript.entries.length === 0) return;
			try {
				const r = await rpc<SessionEntriesResult>('session.entries', { nodeId: s.id, beforeIndex: s.transcript.entries[0].index, limit: PAGE });
				dispatch({ type: 'transcriptPrepend', result: r });
			} catch (e) { fail(e); }
		},
		async loadFullEntry(entry) {
			const s = stateRef.current.session;
			if (!s) return;
			try {
				const full = await rpc<SessionEntryDto>('session.entry', { nodeId: s.id, index: entry.index, epoch: s.transcript.epoch });
				dispatch({ type: 'entryFull', nodeId: s.id, entry: full });
			} catch (e) {
				if (e instanceof RpcError && e.message.includes('history changed')) void reloadEntries(s.id).catch(fail);
				fail(e);
			}
		},
		async loadLater() {
			const s = stateRef.current.session;
			if (!s || !s.transcript.anchored || s.transcript.entries.length === 0) return;
			try {
				const afterIndex = s.transcript.entries[s.transcript.entries.length - 1].index;
				const r = await rpc<SessionEntriesResult>('session.entries', { nodeId: s.id, afterIndex, limit: PAGE });
				dispatch({ type: 'transcriptAppend', result: r });
			} catch (e) { fail(e); }
		},
		async jumpToLatest() {
			const id = openId();
			if (!id) return;
			try { await reloadEntries(id); } catch (e) { fail(e); }
		},
		async jumpToEntry(ref) {
			const frame = captureFrame();
			if (frame) dispatch({ type: 'navPush', frame });
			dispatch({ type: 'preview', preview: null });
			goTo({ nodeId: ref.nodeId, tab: 'session', entryId: ref.entryId, offset: ref.offset, length: ref.length, mark: true });
		},
		async goBack() {
			const top = topFrame(stateRef.current.navStack);
			if (!top) return;
			dispatch({ type: 'navPop' });
			dispatch({ type: 'preview', preview: null });
			goTo({ nodeId: top.nodeId, tab: top.tab, entryId: top.anchorEntryId, mark: false });
		},
		openFileRef(ref) {
			dispatch({ type: 'preview', preview: { handle: ref.refId, name: ref.name, mime: ref.mime, size: ref.size, title: ref.label } });
		},
		async previewLocalPath(entryId, path) {
			const id = openId();
			if (!id) return;
			try {
				const r = await rpc<FilePreviewResult>('file.preview', { nodeId: id, entryId, path });
				if (openId() === id) dispatch({ type: 'preview', preview: { handle: r.handle, name: r.name, mime: r.mime, size: r.size } });
			} catch (e) { fail(e); }
		},
		closePreview() { dispatch({ type: 'preview', preview: null }); },
		setSessionTab(tab) {
			dispatch({ type: 'sessionTab', tab });
			const id = openId();
			if (tab === 'focus' && id) void fetchAttention(id);
		},
		async refreshAttention() { const id = openId(); if (id) await fetchAttention(id); },
		async replyAttention(answers) {
			const id = openId();
			if (!id || answers.length === 0) return null;
			try {
				const r = await deliver<AttentionReplyResult>(actionKeys.reply(id), 'attention.reply', { nodeId: id, answers, ...turnOpts() });
				if (r.skippedIds.length > 0) toast(`${r.skippedIds.length} card(s) were already closed or queued`, 'info');
				const list = await fetchAttention(id);
				// Without the list a queued item cannot be told apart: keep the drafts, they are removed when the item closes.
				const queued = new Set((list?.items ?? []).filter((i) => i.queuedAhead !== undefined).map((i) => i.id));
				const done = list ? r.answeredIds.filter((x) => !queued.has(x)) : [];
				for (const itemId of done) removeKey(`reply.${id}.${itemId}`);
				return done;
			} catch (e) { fail(e); return null; }
		},
		async replyDraft(itemId) {
			const id = openId();
			if (!id) return null;
			// Best effort: an older daemon refuses the method, and the card then starts from its recommendations.
			try { return await rpc<ReplyDraftResult>('draft.get', { nodeId: id, itemId }); } catch { return null; }
		},
		async dismissAttention(itemId) {
			const id = openId();
			if (!id) return;
			try {
				await deliver(actionKeys.dismiss(id, itemId), 'attention.dismiss', { nodeId: id, itemId });
				removeKey(`reply.${id}.${itemId}`);
				await fetchAttention(id);
			} catch (e) { fail(e); }
		},
		async setFavorite(value) {
			const s = stateRef.current.session;
			if (!s?.detail) return;
			const before = s.detail.state;
			dispatch({ type: 'sessionChanged', state: { ...before, favorite: value } });
			try { await deliver(actionKeys.favorite(s.id), 'session.setFavorite', { nodeId: s.id, value }); }
			catch (e) { dispatch({ type: 'sessionChanged', state: before }); fail(e); }
		},
		async setStreaming(enabled, force) {
			const id = openId();
			if (!id) return false;
			try {
				const r = await deliver<{ enabled: boolean; needsConfirm: boolean }>(actionKeys.streaming(id), 'session.setStreaming', { nodeId: id, enabled, ...(force ? { force: true } : {}) });
				if (r.needsConfirm) return true;
				dispatch({ type: 'detailPatch', nodeId: id, patch: { isStreamingMode: r.enabled } });
				return false;
			} catch (e) { fail(e); return false; }
		},
		async switchProfile(profileId, includeDescendants) {
			const s = stateRef.current.session;
			if (!s?.detail) return { error: 'No session is open' };
			const before = s.detail.state;
			try {
				const result = await deliver<SwitchProfileResult>(actionKeys.switchProfile(s.id), 'session.switchProfile', { nodeId: s.id, profileId, ...(includeDescendants ? { includeDescendants: true } : {}) });
				// The daemon's session.changed follows; this shows the result at once.
				const queued = result.queued.some((q) => q.nodeId === s.id);
				if (result.nodeMoved) dispatch({ type: 'sessionChanged', state: { ...before, pinnedProfileId: result.profileId, pinnedProfileName: result.profileName, switchingToProfileName: undefined } });
				else if (queued) dispatch({ type: 'sessionChanged', state: { ...before, switchingToProfileName: result.profileName } });
				dispatch({ type: 'bumpLists' });
				return { result };
			} catch (e) {
				if (e instanceof RpcError && e.code === 401) return { error: 'Signed out' };
				return { error: e instanceof Error ? e.message : String(e) };
			}
		},
		setTurnSettings(patch) {
			const id = openId();
			if (id) dispatch({ type: 'turnSettings', nodeId: id, patch });
		},
		async createSession(anchorId, name) {
			try {
				const r = await deliver<CreateSessionResult>(actionKeys.createSession(anchorId), 'tree.createSession', { anchorId, name });
				setExpanded(r.directoryId, true);
				if (r.groupId) setExpanded(r.groupId, true);
				await refreshTree();
				requestComposerFocus();
				this.openSession(r.session.id);
				return true;
			} catch (e) { fail(e); return false; }
		},
		async hideRecent(id) {
			try {
				await deliver(actionKeys.hideRecent(id), 'recent.hide', { nodeId: id });
				dispatch({ type: 'bumpLists' });
			} catch (e) { fail(e); }
		},
	}), [captureFrame, enter, signedOut, fail, fetchAfter, fetchAttention, fetchQueue, queueAction, goTo, holdWorkers, loadSession, loadWorkers, refreshTree, reloadEntries, resync, startSession, stopSession, toast]);

	return <AppCtx.Provider value={{ state, actions }}>{children}</AppCtx.Provider>;
}

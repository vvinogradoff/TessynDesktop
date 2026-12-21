// @vitest-environment jsdom
import { act, createElement } from 'react';
import { createRoot } from 'react-dom/client';
import type { Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { AttentionAnswer, AttentionItemDto, ReplyDraftResult } from '../api/types';
import { writeJson, writeText } from '../lib/storage';
import { FocusView } from './FocusView';

// Reply drafts read from the daemon (FR.23.19): the real FocusView over a stubbed app context.

const app = vi.hoisted(() => ({
	// Replaced only by a new list, as in the app's state.
	attention: { items: [] as unknown[] },
	read: undefined as unknown as (id: string) => Promise<unknown>,
	reply: undefined as unknown as (a: unknown[]) => Promise<string[] | null>,
}));
vi.mock('../state/AppContext', () => ({
	useApp: () => ({
		state: { serverOffsetMs: 0, session: { id: 'node-1', attention: app.attention } },
		actions: { replyAttention: app.reply, dismissAttention: async () => true, replyDraft: app.read },
	}),
}));
vi.mock('../components/RefList', () => ({ RefList: () => null }));

const item = (id: string, n: number, extra: Partial<AttentionItemDto> = {}): AttentionItemDto => ({
	id, number: n, kind: 'ask', title: id, options: [], status: 'open', createdUtc: '2026-01-01T00:00:00Z', updatedUtc: '2026-01-01T00:00:00Z', ...extra,
});
const questionnaire = (id: string, n: number, extra: Partial<AttentionItemDto> = {}) => item(id, n, {
	questions: [
		{ number: 1, type: 'yesNo', text: 'Go?', choices: [], recommended: 'yes', recommendedChoices: [] },
		{ number: 2, type: 'multi', text: 'Which?', choices: ['Alpha', 'Beta'], recommendedChoices: ['Alpha'] },
	],
	...extra,
});
/** As the daemon sends it: unused fields may be null. */
const draft = (text: string, revision = text, questions?: ReplyDraftResult['questions']): ReplyDraftResult => ({ text, revision, questions });
const answers = (yesNo: string, choices: string[]) =>
	[{ number: 1, value: yesNo, choices: null }, { number: 2, value: null, choices }] as unknown as ReplyDraftResult['questions'];

let host: HTMLDivElement;
let root: Root;
let drafts: Record<string, ReplyDraftResult>;
let reads: string[];
let sent: AttentionAnswer[][];

const render = () => act(async () => { root.render(createElement(FocusView)); });
/** A new attention list, as after attention.changed. */
const relist = (...items: AttentionItemDto[]) => { app.attention = { items }; return render(); };
const card = (id: string) => host.querySelector<HTMLElement>(`[data-item-id="${id}"]`)!;
const box = (id: string) => card(id).querySelector<HTMLTextAreaElement>('textarea[placeholder="Reply..."]')!;
const button = (scope: ParentNode, label: RegExp) => [...scope.querySelectorAll('button')].find((b) => label.test(b.textContent ?? ''))!;
const tick = (id: string) => card(id).querySelector<HTMLInputElement>('.qn-ready input')!;
const click = (el: HTMLElement) => act(async () => { el.click(); });
const type = (id: string, value: string) => act(async () => {
	Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!.call(box(id), value);
	box(id).dispatchEvent(new Event('input', { bubbles: true }));
});
const sendCard = async (id: string) => { await click(tick(id)); await click(button(card(id), /^Reply$/)); return sent.at(-1)![0]; };

beforeEach(() => {
	(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
	localStorage.clear();
	drafts = {};
	reads = [];
	sent = [];
	app.attention = { items: [] };
	app.read = async (id) => { reads.push(id); return drafts[id] ?? draft('', ''); };
	app.reply = async (a) => { sent.push(a as AttentionAnswer[]); return null; };
	host = document.createElement('div');
	document.body.append(host);
	root = createRoot(host);
});
afterEach(() => {
	act(() => root.unmount());
	host.remove();
});

describe('reply drafts of the daemon', () => {
	it('fill the reply text and the questionnaire answers over the recommendations', async () => {
		drafts.q1 = draft('from the desktop', 'r1', answers('no', ['Beta']));
		await relist(questionnaire('q1', 1), item('plain', 2));
		expect(box('q1').value).toBe('from the desktop');
		expect(await sendCard('q1')).toEqual({ itemId: 'q1', text: 'from the desktop', questions: [{ number: 1, value: 'no' }, { number: 2, choices: ['Beta'] }] });
		expect(box('plain').value).toBe('');
	});

	it('lose to a local draft', async () => {
		writeText('reply.node-1.q1', 'typed here');
		writeJson('reply.q.node-1.q1', { questions: [{ number: 1, value: 'yes' }, { number: 2, choices: [] }] });
		drafts.q1 = draft('from the desktop', 'r1', answers('no', ['Beta']));
		await relist(questionnaire('q1', 1));
		expect(reads).toEqual([]);
		expect(await sendCard('q1')).toEqual({ itemId: 'q1', text: 'typed here', questions: [{ number: 1, value: 'yes' }, { number: 2, choices: [] }] });
	});

	it('do not overwrite what is typed while they are on the way', async () => {
		let arrive!: (d: ReplyDraftResult) => void;
		app.read = () => new Promise((r) => { arrive = r as (d: ReplyDraftResult) => void; });
		await relist(item('plain', 1));
		await type('plain', 'mine');
		await act(async () => { arrive(draft('from the desktop')); });
		expect(box('plain').value).toBe('mine');
	});

	it('are not read for a queued answer, and are read when the item reopens', async () => {
		await relist(item('plain', 1, { queuedAhead: 0 }));
		expect(reads).toEqual([]);
		drafts.plain = draft('handed back');
		await relist(item('plain', 1));
		expect(box('plain').value).toBe('handed back');
	});

	it('are read again on a new list, and a changed answer unticks the card', async () => {
		drafts.q1 = draft('', 'r1', answers('no', []));
		await relist(questionnaire('q1', 1));
		await click(tick('q1'));
		await relist(questionnaire('q1', 1));
		expect(tick('q1').checked).toBe(true);
		drafts.q1 = draft('', 'r2', answers('yes', ['Beta']));
		await relist(questionnaire('q1', 1));
		expect(tick('q1').checked).toBe(false);
	});

	it('that cannot be read leave the card at its recommendations', async () => {
		app.read = async () => null;
		await relist(questionnaire('q1', 1));
		expect(await sendCard('q1')).toEqual({ itemId: 'q1', text: '', questions: [{ number: 1, value: 'yes' }, { number: 2, choices: ['Alpha'] }] });
	});
});

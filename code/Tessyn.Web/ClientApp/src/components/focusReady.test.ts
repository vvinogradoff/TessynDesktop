// @vitest-environment jsdom
import { act, createElement } from 'react';
import { createRoot } from 'react-dom/client';
import type { Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { AttentionAnswer, AttentionItemDto } from '../api/types';
import { FocusView } from './FocusView';

// "I'm ready to send answers" (FR.23.45): the real FocusView over a stubbed app context.

const app = vi.hoisted(() => ({ items: [] as unknown[], reply: undefined as unknown as (a: unknown[]) => Promise<boolean> }));
vi.mock('../state/AppContext', () => ({
	useApp: () => ({
		state: { serverOffsetMs: 0, session: { id: 'node-1', attention: { items: app.items } } },
		actions: { replyAttention: app.reply, dismissAttention: async () => true, replyDraft: async () => null },
	}),
}));
vi.mock('../components/RefList', () => ({ RefList: () => null }));

const READY = "I'm ready to send answers";

const item = (id: string, n: number, extra: Partial<AttentionItemDto> = {}): AttentionItemDto => ({
	id, number: n, kind: 'ask', title: id, options: [], status: 'open', createdUtc: '2026-01-01T00:00:00Z', updatedUtc: '2026-01-01T00:00:00Z', ...extra,
});
const questionnaire = (id: string, n: number, text = 'Go?') =>
	item(id, n, { questions: [{ number: 1, type: 'yesNo', text, choices: [], recommended: 'yes', recommendedChoices: [] }] });

let host: HTMLDivElement;
let root: Root;
let sent: AttentionAnswer[][];

const render = () => act(() => root.render(createElement(FocusView)));
const card = (id: string) => host.querySelector<HTMLElement>(`[data-item-id="${id}"]`)!;
const tick = (id: string) => card(id).querySelector<HTMLInputElement>('input[type="checkbox"]');
const button = (scope: ParentNode, label: RegExp) => [...scope.querySelectorAll('button')].find((b) => label.test(b.textContent ?? ''));
const reply = (id: string) => button(card(id), /^Reply$/)!;
const sendAll = () => button(host, /^Send answers/);
const click = (el: HTMLElement) => act(async () => { el.click(); });
const ctrlEnter = (id: string, modifier: 'ctrlKey' | 'metaKey' = 'ctrlKey') => act(async () => {
	card(id).querySelector('textarea[placeholder="Reply..."]')!.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', [modifier]: true, bubbles: true }));
});
const sentIds = () => sent.map((s) => s.map((a) => a.itemId));

beforeEach(() => {
	(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
	localStorage.clear();
	sent = [];
	app.reply = async (a) => { sent.push(a as AttentionAnswer[]); return false; };
	app.items = [questionnaire('q1', 1), questionnaire('q2', 2), item('plain', 3)];
	host = document.createElement('div');
	document.body.append(host);
	root = createRoot(host);
});
afterEach(() => {
	act(() => root.unmount());
	host.remove();
});

describe('ready to send answers', () => {
	it('is unticked by default, only on questionnaire cards, and Reply is disabled with a tooltip', () => {
		render();
		expect(tick('q1')!.checked).toBe(false);
		expect(tick('q1')!.parentElement!.textContent).toBe(READY);
		expect(tick('plain')).toBeNull();
		expect(reply('q1').disabled).toBe(true);
		expect(reply('q1').title).toBe(`Tick "${READY}" first`);
		expect(reply('plain').title).toBe('');
		expect(sendAll()!.textContent).toBe('Send answers (0)');
		expect(sendAll()!.disabled).toBe(true);
	});

	it('enables Reply when ticked and disables it again when unticked', async () => {
		render();
		await click(tick('q1')!);
		expect(reply('q1').disabled).toBe(false);
		expect(reply('q1').title).toBe('');
		await click(tick('q1')!);
		expect(reply('q1').disabled).toBe(true);
	});

	it('is not ticked by changing an answer', async () => {
		render();
		await click(card('q1').querySelector<HTMLElement>('[role="radio"]:not(.on)')!);
		expect(tick('q1')!.checked).toBe(false);
	});

	it('counts and sends only the ready questionnaire cards and the other non-empty cards', async () => {
		localStorage.clear();
		render();
		await click(tick('q2')!);
		expect(sendAll()!.textContent).toBe('Send answers (1)');
		await click(sendAll()!);
		expect(sentIds()).toEqual([['q2']]);

		app.items = [questionnaire('q1', 1), questionnaire('q2', 2), item('plain', 3, { options: ['Yes'] })];
		render();
		await click(button(card('plain'), /^Yes$/)!);
		expect(sendAll()!.textContent).toBe('Send answers (2)');
		await click(sendAll()!);
		expect(sentIds()[1]).toEqual(['q2', 'plain']);
	});

	it('blocks Ctrl/Cmd+Enter on an unticked card and sends once it is ticked', async () => {
		render();
		await ctrlEnter('q1');
		await ctrlEnter('q1', 'metaKey');
		expect(sent).toEqual([]);
		await click(tick('q1')!);
		await ctrlEnter('q1');
		expect(sentIds()).toEqual([['q1']]);
	});

	it('unticks a re-posted card, also when the old questions come back', async () => {
		render();
		await click(tick('q1')!);
		app.items = [questionnaire('q1', 1, 'Go now?')];
		await act(async () => { render(); });
		expect(tick('q1')!.checked).toBe(false);
		expect(reply('q1').disabled).toBe(true);
		app.items = [questionnaire('q1', 1)];
		await act(async () => { render(); });
		expect(tick('q1')!.checked).toBe(false);
	});

	it('drops edited answers when the item is re-posted with other questions of the same shape', async () => {
		vi.useFakeTimers();
		try {
			const no = () => [...card('q1').querySelectorAll<HTMLElement>('[role="radio"]')].find((b) => /^No/.test(b.textContent ?? ''))!;
			render();
			await click(no());
			expect(no().getAttribute('aria-checked')).toBe('true');
			await act(async () => { vi.advanceTimersByTime(5000); });   // the draft is stored too
			expect(localStorage.length).toBe(1);
			await act(async () => { render(); });
			expect(no().getAttribute('aria-checked')).toBe('true');   // the same questions keep the answer
			app.items = [questionnaire('q1', 1, 'Delete the old data?')];
			await act(async () => { render(); });
			expect(no().getAttribute('aria-checked')).toBe('false');
		} finally {
			vi.useRealTimers();
		}
	});

	it('is not kept: a new view starts unticked and nothing goes to local storage', async () => {
		render();
		await click(tick('q1')!);
		expect(localStorage.length).toBe(0);
		act(() => root.unmount());
		root = createRoot(host);
		render();
		expect(tick('q1')!.checked).toBe(false);
	});
});

// @vitest-environment jsdom
import { act, createElement } from 'react';
import { createRoot } from 'react-dom/client';
import type { Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { resetDeliveries } from '../api/delivery';
import { setTransport } from '../api/rpc';
import { readText } from '../lib/storage';
import { createMockTransport } from '../mock/daemon';
import type { MockDaemon } from '../mock/daemon';
import { AppProvider } from '../state/AppContext';
import { SessionView } from './SessionView';

// The mock daemon paints its sample picture on a canvas, which jsdom does not have.
const context = new Proxy({} as Record<string, unknown>, { get: (t, k: string) => t[k] ?? (() => ({ addColorStop: () => {} })) });
vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockImplementation((() => context) as never);
vi.spyOn(HTMLCanvasElement.prototype, 'toDataURL').mockReturnValue('data:image/png;base64,AAAA');

// TC.ST.01.14: the real session view and state over the mock daemon, driven by its queue events (FR.12.38-FR.12.40).

let host: HTMLDivElement;
let root: Root;
let daemon: MockDaemon;
let nodeId: string;

const pause = (ms: number) => act(() => new Promise<void>((r) => setTimeout(r, ms)));
async function until<T>(read: () => T | null | undefined | false, what: string): Promise<T> {
	for (let i = 0; i < 200; i++) {
		const v = read();
		if (v) return v;
		await pause(25);
	}
	throw new Error(`Not reached: ${what}`);
}

const q = <T extends Element = HTMLElement>(sel: string) => host.querySelector<T>(sel);
const rows = () => [...host.querySelectorAll<HTMLElement>('[data-testid="queue-row"]')];
const button = (scope: ParentNode, label: RegExp) => [...scope.querySelectorAll('button')].find((b) => label.test(b.textContent ?? ''));
const click = (el: HTMLElement) => act(async () => { el.click(); });
const rpc = (method: string, params: Record<string, unknown> = {}) => act(async () => { daemon.handle(method, { nodeId, ...params }); });
const sessionNamed = (name: string) => [...daemon.sessions.values()].find((s) => s.name === name)!;

async function mount(name: string) {
	nodeId = sessionNamed(name).id;
	window.location.hash = `#/s/${nodeId}`;
	root = createRoot(host);
	await act(async () => root.render(createElement(AppProvider, null, createElement(SessionView))));
	await until(() => q('[data-testid="transcript"]')?.textContent?.includes('Topic'), 'the transcript');
}

beforeEach(() => {
	(globalThis as { IS_REACT_ACT_ENVIRONMENT?: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
	localStorage.clear();
	sessionStorage.setItem('tessyn.mock.auth', 'vitaly@example.com');
	resetDeliveries();
	const mock = createMockTransport();
	daemon = mock.daemon;
	setTransport(mock.transport);
	host = document.createElement('div');
	document.body.append(host);
});
afterEach(async () => {
	await act(async () => root.unmount());
	host.remove();
	window.location.hash = '';
	await pause(20);
});

/** A turn that runs and messages queued behind it (the live session never ends its turn). */
async function queueBehindLive(...texts: string[]) {
	await mount('Live: nightly import monitor');
	for (const text of texts) await rpc('session.send', { text });
	await until(() => rows().length === texts.length, 'the queue rows');
}

describe('queue strip', () => {
	it('is hidden with an empty queue and appears from the queue events, in run order', async () => {
		await mount('Live: nightly import monitor');
		expect(q('[data-testid="queue-strip"]')).toBeNull();
		await rpc('session.send', { text: 'first follow-up\nsecond line' });
		await rpc('session.send', { text: 'second follow-up' });
		await until(() => rows().length === 2, 'two rows');
		expect(rows().map((r) => r.querySelector('.queue-line')!.textContent)).toEqual(['first follow-up', 'second follow-up']);
		expect(rows()[0].querySelector('.queue-source')!.textContent).toBe('web');
		expect(button(rows()[0], /^Remove$/)).toBeDefined();
		expect(button(rows()[0], /^Send now \(into the running turn\)$/)).toBeDefined();
	});

	it('says that Send now stops the running turn without a streaming process', async () => {
		await mount('Relay connector backoff');
		await rpc('session.send', { text: 'run' });
		await rpc('session.send', { text: 'behind it' });
		await until(() => rows().length === 1, 'the row');
		expect(button(rows()[0], /^Send now \(stops the running turn\)$/)).toBeDefined();
	});

	it('Remove drops the row and leaves no queued bubble', async () => {
		await mount('Live: nightly import monitor');
		const box = q<HTMLTextAreaElement>('textarea[aria-label="Message"]')!;
		await act(async () => {
			Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!.call(box, 'typed on the phone');
			box.dispatchEvent(new Event('input', { bubbles: true }));
		});
		await click(button(host, /^Send$/)!);
		await until(() => rows().length === 1, 'the row');
		await until(() => !q('[data-testid="pending"]'), 'no bubble for a queued message');
		await click(button(rows()[0], /^Remove$/)!);
		await until(() => rows().length === 0, 'the row gone');
		expect(q('[data-testid="pending"]')).toBeNull();
		await until(() => host.textContent!.includes('[Stopped] Not sent (1): web "typed on the phone"'), 'the not-sent line');
	});

	it('lists held items under their heading with Deliver now and Discard', async () => {
		await mount('Relay connector backoff');
		await act(async () => daemon.addHeld(nodeId, 'worker finished'));
		await until(() => rows().length === 1, 'the held row');
		expect(q('[data-testid="queue-strip"]')!.textContent).toContain('Held after Stop');
		expect(rows()[0].dataset.state).toBe('held');
		expect(button(rows()[0], /^Deliver now$/)).toBeDefined();
		await click(button(rows()[0], /^Discard$/)!);
		await until(() => rows().length === 0, 'discarded');
	});
});

describe('Stop', () => {
	it('is offered while a turn runs, shows what it did and clears the strip', async () => {
		await queueBehindLive('one', 'two');
		await click(q('button[aria-label="Stop"]')!);
		const notice = await until(() => q('[data-testid="stop-notice"]'), 'the notice');
		expect(notice.textContent).toBe('Stopped. 2 messages not sent.');
		await until(() => rows().length === 0 && !q('button[aria-label="Stop"]'), 'idle');
		expect(q('[data-testid="pending"]')).toBeNull();
		expect(q('[data-testid="transcript"]')!.textContent).toContain('[Stopped] Not sent (2)');
	});

	it('the notice goes away on the next send', async () => {
		await queueBehindLive('one');
		await click(q('button[aria-label="Stop"]')!);
		await until(() => q('[data-testid="stop-notice"]'), 'the notice');
		const box = q<HTMLTextAreaElement>('textarea[aria-label="Message"]')!;
		await act(async () => {
			Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!.call(box, 'again');
			box.dispatchEvent(new Event('input', { bubbles: true }));
		});
		await click(button(host, /^Send$/)!);
		await until(() => !q('[data-testid="stop-notice"]'), 'notice gone');
	});

	it('is offered while only a worker runs', async () => {
		await mount('Orchestrate WPF rewrite');
		await until(() => q('button[aria-label="Stop"]'), 'Stop');
		await click(q('button[aria-label="Stop"]')!);
		const notice = await until(() => q('[data-testid="stop-notice"]'), 'the notice');
		expect(notice.textContent).toBe('Stopped. 2 workers stopped.');
	});
});

describe('Focus answers behind a running turn', () => {
	it('show Queued (n ahead), cannot be sent twice, and come back with the answer after Remove', async () => {
		await mount('Importer: schema drift');
		await rpc('session.send', { text: 'a long turn' });
		await rpc('session.send', { text: 'ahead of the answer' });
		await click(button(host, /^Focus/)!);
		const card = () => [...host.querySelectorAll<HTMLElement>('[data-testid="focus-card"]')].find((c) => c.textContent!.includes('Drop the legacy column?'))!;
		await until(() => card(), 'the card');
		const box = card().querySelector('textarea')!;
		await act(async () => {
			Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!.call(box, 'Drop it');
			box.dispatchEvent(new Event('input', { bubbles: true }));
		});
		await click(button(card(), /^Reply$/)!);
		await until(() => card().querySelector('[data-testid="card-queued"]')?.textContent === 'Queued (1 ahead)', 'queued state');
		expect(button(card(), /^Reply$/)!.disabled).toBe(true);
		// The queued state shows before the send has read its own list; a Remove in between would look like an answer not queued.
		await pause(500);

		const itemId = card().dataset.itemId!;
		const queued = (daemon.handle('session.queue.get', { nodeId }) as { items: { id: string; focusItemIds?: string[] }[] }).items.find((i) => i.focusItemIds?.includes(itemId))!;
		await rpc('session.queue.remove', { itemId: queued.id });
		await act(async () => { daemon.emit('attention.changed', { nodeId, summary: { openCount: 1, allOpenCount: 1 } }); });
		await until(() => card() && !card().querySelector('[data-testid="card-queued"]'), 'open again');
		expect(card().querySelector('textarea')!.value).toBe('Drop it');
		expect(readText(`reply.${nodeId}.${itemId}`)).toBe('Drop it');

		// Another browser has no local draft: the card is filled from the daemon's (FR.23.19).
		await act(async () => root.unmount());
		localStorage.clear();
		await mount('Importer: schema drift');
		await click(button(host, /^Focus/)!);
		await until(() => card()?.querySelector('textarea')?.value === 'Drop it', 'the draft of the daemon');
		expect(readText(`reply.${nodeId}.${itemId}`)).toBe('');
	});
});

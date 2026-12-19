import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { expectNoHorizontalOverflow } from './helpers';

// Delivery of mutating actions (ISSUE: web taps that seemed to do nothing): the button is disabled at once, shows "…" in dark grey once the
// server has the request, "Retrying n/5…" while it retries, and is back to normal when the desktop took it or when the delivery failed.
// The mock holds a delivery at the desktop (window.__mock.deliveryHold) so every state can be looked at.

interface MockHooks {
	deliveryHold(on: boolean): void;
	deliveryProgress(state: string, attempt: number): void;
	deliveryRelease(): void;
	deliveryFail(message: string): void;
	deliveryDropEvents(on: boolean): void;
	fastPoll(): void;
}
const hook = <K extends keyof MockHooks>(page: Page, name: K, ...args: Parameters<MockHooks[K]>) =>
	page.evaluate(({ n, a }) => (window as unknown as { __mock: Record<string, (...x: unknown[]) => void> }).__mock[n](...a), { n: name as string, a: args as unknown[] });

async function login(page: Page) {
	await page.goto('/');
	await page.getByLabel('Email').fill('vitaly@example.com');
	await page.getByLabel('Password').fill('secret');
	await page.getByRole('button', { name: 'Sign in' }).click();
	await expect(page.getByRole('button', { name: 'Sessions', exact: true })).toBeVisible();
}

async function openFromRecent(page: Page, name: string) {
	await login(page);
	if ((await page.getByRole('button', { name: 'Sessions', exact: true }).getAttribute('aria-pressed')) !== 'true') await page.getByRole('button', { name: 'Sessions', exact: true }).click();
	await page.getByRole('tab', { name: 'Recent' }).click();
	await page.locator('.tab.active .srow', { hasText: name }).first().click();
}

async function openFocusCard(page: Page) {
	await openFromRecent(page, 'Importer: schema drift');
	await page.getByRole('tab', { name: /^Focus/ }).click();
	const card = page.getByTestId('focus-card').filter({ hasText: 'Approve the schema migration plan' });
	await expect(card).toBeVisible();
	await card.getByRole('checkbox', { name: "I'm ready to send answers" }).check();   // FR.23.45
	return card;
}

test.describe('delivery of a Send', () => {
	test('disabled at once, "…" when the server has it, the retry count, and back to normal when the desktop took it', async ({ page }, info) => {
		await openFromRecent(page, 'Web client - SPA design');
		await hook(page, 'deliveryHold', true);
		const box = page.getByPlaceholder('Message…');
		await box.fill('Hello from the delivery test');
		const send = page.locator('.composer .send');
		await expect(send).toHaveText('Send');
		await expect(send).toBeEnabled();

		await send.click();
		await expect(send).toBeDisabled();

		// accepted by the server, not yet by the desktop
		await expect(send).toHaveText('…');
		await expect(send).toHaveAttribute('data-delivery', 'accepted');
		expect(await send.evaluate((el) => getComputedStyle(el).backgroundColor)).toBe('rgb(75, 85, 99)');
		await expect(page.getByTestId('pending')).toBeVisible();

		// the server retries: the number is on the button, and a warning says so once
		await hook(page, 'deliveryProgress', 'retrying', 2);
		await expect(send).toHaveText('Retrying 2/5…');
		await expect(page.locator('.toast.warning')).toContainText('retrying (2/5)');
		await expectNoHorizontalOverflow(page, `${info.project.name} / send retrying`);
		await hook(page, 'deliveryProgress', 'retrying', 3);
		await expect(send).toHaveText('Retrying 3/5…');
		await expect(page.locator('.toast.warning')).toHaveCount(1);

		// the desktop took it: the normal label and colours are back
		await hook(page, 'deliveryRelease');
		await expect(send).toHaveText('Send');
		await expect(send).not.toHaveAttribute('data-delivery', /.+/);
		await expect(page.locator('.msg.user:not(.pending) .text', { hasText: 'Hello from the delivery test' })).toBeVisible();
	});

	test('a failed delivery shows the error, restores the label and the text, and the button is enabled again', async ({ page }) => {
		await openFromRecent(page, 'Web client - SPA design');
		await hook(page, 'deliveryHold', true);
		const box = page.getByPlaceholder('Message…');
		await box.fill('This one will not arrive');
		const send = page.locator('.composer .send');
		await expect(send).toBeEnabled();

		await send.click();
		await expect(send).toHaveText('…');
		await hook(page, 'deliveryFail', 'Daemon offline');

		await expect(page.locator('.toast.error')).toContainText('Daemon offline');
		await expect(send).toHaveText('Send');
		await expect(box).toHaveValue('This one will not arrive');
		await expect(send).toBeEnabled();
		await expect(page.getByTestId('pending')).toHaveCount(0);
	});
});

test.describe('delivery of a Focus reply', () => {
	test('Reply shows accepted and retrying, Dismiss stays independent, and the card closes when the desktop took it', async ({ page }, info) => {
		const card = await openFocusCard(page);
		await hook(page, 'deliveryHold', true);
		const reply = card.getByRole('button', { name: 'Reply', exact: true });
		await expect(reply).toBeEnabled();

		await reply.click();
		await expect(reply).toBeDisabled();
		await expect(reply).toHaveText('…');
		await expect(reply).toHaveAttribute('data-delivery', 'accepted');
		await expect(page.getByRole('button', { name: /^Send answers/ })).toBeDisabled();   // one reply at a time per session
		await expect(card.getByRole('button', { name: 'Dismiss' })).toBeEnabled();

		await hook(page, 'deliveryProgress', 'retrying', 2);
		await expect(reply).toHaveText('Retrying 2/5…');
		await expectNoHorizontalOverflow(page, `${info.project.name} / reply retrying`);

		await hook(page, 'deliveryRelease');
		await expect(page.getByTestId('focus-card').filter({ hasText: 'Approve the schema migration plan' })).toHaveCount(0);
	});

	test('a failed Reply shows the error and gives the button its label back with the card and its answers kept', async ({ page }) => {
		const card = await openFocusCard(page);
		await card.getByRole('textbox', { name: /Reply to/ }).fill('My note for later');
		await hook(page, 'deliveryHold', true);
		const reply = card.getByRole('button', { name: 'Reply', exact: true });

		await reply.click();
		await expect(reply).toHaveText('…');
		await hook(page, 'deliveryFail', 'Daemon timeout');

		await expect(page.locator('.toast.error')).toContainText('Daemon timeout');
		await expect(reply).toHaveText('Reply');
		await expect(reply).toBeEnabled();
		await expect(card.getByRole('textbox', { name: /Reply to/ })).toHaveValue('My note for later');
		await expect(card).toBeVisible();
	});

	test('an outcome whose event was lost is learned by asking the server', async ({ page }) => {
		const card = await openFocusCard(page);
		await hook(page, 'fastPoll');
		await hook(page, 'deliveryDropEvents', true);
		const reply = card.getByRole('button', { name: 'Reply', exact: true });

		await reply.click();

		await expect(page.getByTestId('focus-card').filter({ hasText: 'Approve the schema migration plan' })).toHaveCount(0, { timeout: 10_000 });
	});

	test('portrait and landscape: the retry label does not overflow', async ({ page }) => {
		const card = await openFocusCard(page);
		await hook(page, 'deliveryHold', true);
		await expect(card.getByRole('button', { name: 'Reply', exact: true })).toBeEnabled();
		await card.getByRole('button', { name: 'Reply', exact: true }).click();
		await expect(card.locator('[data-delivery="accepted"]')).toHaveText('…');
		await hook(page, 'deliveryProgress', 'retrying', 4);
		await expect(card.locator('[data-delivery="retrying"]')).toHaveText('Retrying 4/5…');

		await expectNoHorizontalOverflow(page, 'portrait');
		await page.setViewportSize({ width: 844, height: 390 });
		await expectNoHorizontalOverflow(page, 'landscape');
	});
});

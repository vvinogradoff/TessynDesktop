import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { expectNoHorizontalOverflow } from './helpers';

// The queue strip and the Stop notice (FR.12.38, FR.12.40, TC.ST.01.14) on a phone screen, against the mock backend.

interface MockHook { liveId(): string; addHeld(nodeId: string, text: string): void }

async function openLive(page: Page): Promise<void> {
	await page.goto('/');
	if (await page.getByLabel('Email').waitFor({ timeout: 5000 }).then(() => true, () => false)) {
		await page.getByLabel('Email').fill('vitaly@example.com');
		await page.getByLabel('Password').fill('secret');
		await page.getByRole('button', { name: 'Sign in' }).click();
	}
	await expect(page.getByRole('button', { name: 'Sessions', exact: true })).toBeVisible();
	const id = await page.evaluate(() => (window as unknown as { __mock: MockHook }).__mock.liveId());
	await page.evaluate((x) => { window.location.hash = `#/s/${x}`; }, id);
	await expect(page.getByRole('button', { name: 'Stop', exact: true })).toBeVisible();
}

async function send(page: Page, text: string): Promise<void> {
	await page.getByRole('textbox', { name: 'Message' }).fill(text);
	await page.locator('.composer .btn.send').click();
}

test.describe('queue strip', () => {
	test('queued and held rows fit the screen; Stop says what it did', async ({ page }, info) => {
		await openLive(page);
		const long = `a very long follow-up ${'word '.repeat(30)}${'x'.repeat(80)}`;
		await send(page, long);
		await send(page, 'second one');
		const rows = page.getByTestId('queue-row');
		await expect(rows).toHaveCount(2);
		await expect(rows.first().getByRole('button', { name: 'Remove' })).toBeInViewport();
		await expect(rows.first().getByRole('button', { name: 'Send now (into the running turn)' })).toBeInViewport();
		await expect(page.getByTestId('pending')).toHaveCount(0);
		await expectNoHorizontalOverflow(page, `${info.project.name} / queue strip`);
		await page.screenshot({ path: `screenshots/queue-strip-${info.project.name}.png` });

		const id = await page.evaluate(() => (window as unknown as { __mock: MockHook }).__mock.liveId());
		await page.evaluate((x) => (window as unknown as { __mock: MockHook }).__mock.addHeld(x, 'worker finished'), id);
		await expect(page.getByText('Held after Stop')).toBeAttached();
		await expectNoHorizontalOverflow(page, `${info.project.name} / held rows`);

		await page.getByRole('button', { name: 'Stop', exact: true }).click();
		await expect(page.getByTestId('stop-notice')).toHaveText('Stopped. 2 messages not sent, 1 held until your next message.');
		await expect(page.locator('[data-testid="queue-row"][data-state="queued"]')).toHaveCount(0);
		await expect(page.getByRole('button', { name: 'Stop', exact: true })).toHaveCount(0);
		await expectNoHorizontalOverflow(page, `${info.project.name} / after Stop`);
	});
});

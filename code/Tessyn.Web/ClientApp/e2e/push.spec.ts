import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { expectNoHorizontalOverflow } from './helpers';

async function login(page: Page, query = '') {
	await page.goto('/' + query);
	await page.getByLabel('Email').fill('vitaly@example.com');
	await page.getByLabel('Password').fill('secret');
	await page.getByRole('button', { name: 'Sign in' }).click();
	await expect(page.getByText('No session open')).toBeVisible();
}

const openMenu = (page: Page) => page.getByRole('button', { name: 'Menu' }).click();

test.describe('notifications menu item', () => {
	test('off -> on -> off, no overflow', async ({ page }, info) => {
		await login(page);
		await openMenu(page);
		const item = page.getByRole('menuitem', { name: /^Notifications/ });
		await expect(item).toHaveText('Notifications: off');
		await expect(item).toBeEnabled();
		await expectNoHorizontalOverflow(page, `${info.project.name} / menu, notifications off`);

		await item.click();
		await expect(page.getByText('Notifications are on')).toBeVisible();
		await openMenu(page);
		await expect(page.getByRole('menuitem', { name: /^Notifications/ })).toHaveText('Notifications: on');

		await page.getByRole('menuitem', { name: /^Notifications/ }).click();
		await expect(page.getByText('Notifications are off')).toBeVisible();
	});

	for (const [state, text] of [
		['needs-install', 'Notifications: add to Home Screen first'],
		['blocked', 'Notifications: blocked in Settings'],
		['unsupported', 'Notifications: not supported'],
	] as const) {
		test(`${state} is shown and cannot be toggled, no overflow`, async ({ page }, info) => {
			await login(page, `?push=${state}`);
			await openMenu(page);
			const item = page.getByRole('menuitem', { name: /^Notifications/ });
			await expect(item).toHaveText(text);
			await expect(item).toBeDisabled();
			await expectNoHorizontalOverflow(page, `${info.project.name} / menu, ${state}`);
		});
	}

	test('a notification click message opens the session on its Focus tab', async ({ page }) => {
		await login(page);
		await page.getByRole('button', { name: 'Open sessions' }).click();
		await expect(page.getByTestId('tree-tab')).toBeVisible();
		const liveId = await page.evaluate(() => (window as unknown as { __mock: { liveId(): string } }).__mock.liveId());

		await page.evaluate((nodeId) => {
			navigator.serviceWorker.dispatchEvent(new MessageEvent('message', { data: { type: 'tessyn-open-focus', nodeId } }));
		}, liveId);

		await expect(page.getByRole('tab', { name: /^Focus/ })).toHaveAttribute('aria-selected', 'true');
		await expect(page).toHaveURL(new RegExp('#/s/'));
	});
});

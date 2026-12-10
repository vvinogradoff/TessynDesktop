import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { expectNoHorizontalOverflow } from './helpers';

// "Open in browser" (mock backend): GitHub links go through the /go hop, the settings screen edits the list and the method.

const STRESS = 'HSE-225 portrait stress';
const GO = /\/go\?u=https%3A%2F%2Fgithub\.com%2F/;

async function login(page: Page) {
	await page.goto('/');
	if (await page.getByText('No session open').isVisible().catch(() => false)) return;
	await page.getByLabel('Email').fill('vitaly@example.com');
	await page.getByLabel('Password').fill('secret');
	await page.getByRole('button', { name: 'Sign in' }).click();
	await expect(page.getByText('No session open')).toBeVisible();
}

async function openStress(page: Page) {
	// after a reload the app restores the open session from the URL hash: wait for the page to settle, reuse it if it is open
	await expect(page.getByText('No session open').or(page.locator('.sv-tags .chip').first())).toBeVisible();
	if (await page.locator('.sv-header', { hasText: STRESS }).count() && await page.locator('.sv-tags .chip').first().isVisible()) return;
	if ((await page.getByRole('button', { name: 'Sessions', exact: true }).getAttribute('aria-pressed')) !== 'true') await page.getByRole('button', { name: 'Sessions', exact: true }).click();
	await page.getByRole('tab', { name: 'Recent' }).click();
	await page.locator('.tab.active .srow', { hasText: STRESS }).first().click();
	await expect(page.locator('.sv-tags .chip').first()).toBeVisible();
}

const gh = (page: Page) => page.locator('.sv-tags a.chip[href*="github.com"], .sv-tags a.chip[href*="%2F%2Fgithub.com"]').first();
const openDialog = async (page: Page) => {
	await page.getByRole('button', { name: 'Menu' }).click();
	await page.getByRole('menuitem', { name: 'Open in browser…' }).click();
	await expect(page.getByRole('dialog', { name: 'Open in browser' })).toBeVisible();
};

test.describe('open in browser', () => {
	test.beforeEach(async ({ page, context }) => {
		// /go does not exist on the static mock server: answer it so a followed link does not fail
		await context.route('**/go?**', (r) => r.fulfill({ status: 200, contentType: 'text/html', body: 'ok' }));
		await login(page);
	});

	test('a tag chip and a markdown GitHub link go through /go; other hosts do not', async ({ page }) => {
		// the default is now 'Always Safari'; this test covers the server-redirect method
		await page.evaluate(() => localStorage.setItem('tessyn.browserLinks.v2', JSON.stringify({ hosts: ['github.com', '*.github.com'], strategy: 'redirect' })));
		await openStress(page);
		const chip = gh(page);
		await expect(chip).toHaveAttribute('href', GO);
		const md = page.locator('.md a[href*="github.com"]').first();
		await expect(md).toBeVisible();
		await md.dispatchEvent('pointerdown'); // the rewrite happens when the finger goes down (and on click)
		await expect(md).toHaveAttribute('href', GO);
		const other = page.locator('.md a[href^="https://example.com"]').first();
		if (await other.count()) await expect(other).toHaveAttribute('href', /^https:\/\/example\.com/);
	});

	test('on an iPhone the default turns listed links into x-safari-https links', async ({ page }) => {
		await page.addInitScript(() => Object.defineProperty(navigator, 'userAgent', { get: () => 'Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X)' }));
		await page.reload();
		await openStress(page);
		await expect(gh(page)).toHaveAttribute('href', /^x-safari-https:\/\/github\.com\//);
	});

	test('the settings dialog adds, removes and resets sites and switches the method, no overflow in portrait and landscape', async ({ page }) => {
		await openStress(page);
		await openDialog(page);
		const hosts = page.getByTestId('bl-hosts');
		await expect(hosts).toContainText('github.com');
		await expectNoHorizontalOverflow(page, 'dialog portrait');

		await page.getByRole('button', { name: 'Remove github.com', exact: true }).click();
		await page.getByRole('button', { name: 'Remove *.github.com' }).click();
		await expect(hosts).toContainText('No sites');
		await page.getByLabel('Add a site').fill('not a host');
		await page.getByRole('button', { name: 'Add', exact: true }).click();
		await expect(page.getByRole('alert')).toBeVisible();
		await page.getByLabel('Add a site').fill('https://Example.com/x');
		await page.getByRole('button', { name: 'Add', exact: true }).click();
		await expect(hosts).toContainText('example.com');

		await page.setViewportSize({ width: 844, height: 390 });
		await expectNoHorizontalOverflow(page, 'dialog landscape');
		await page.setViewportSize({ width: 390, height: 844 });

		await page.getByRole('button', { name: 'Reset to defaults' }).click();
		await expect(hosts).toContainText('github.com');
		await page.getByLabel('Method').selectOption('page');
		await page.getByRole('button', { name: 'Done' }).click();

		// method "page" is used by the chips right away (they re-read the setting on render)
		await page.reload();
		await openStress(page);
		await expect(gh(page)).toHaveAttribute('href', /&m=page$/);
	});

	test('direct method leaves the links alone', async ({ page }) => {
		await openStress(page);
		await openDialog(page);
		await page.getByLabel('Method').selectOption('direct');
		await page.getByRole('button', { name: 'Done' }).click();
		await expect(gh(page)).toHaveAttribute('href', /^https:\/\/github\.com\//);
	});
});

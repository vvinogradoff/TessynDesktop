import { expect } from '@playwright/test';
import type { Page } from '@playwright/test';

export const openPanel = async (page: Page) => {
	if (await page.getByTestId('tree-tab').isVisible().catch(() => false)) return;
	await page.getByRole('button', { name: 'Sessions', exact: true }).click();
};

export const row = (page: Page, text: string) => page.locator('.tab.active .srow', { hasText: text }).first();

// The daemon seeds directories collapsed (desktop default), so a directory is expanded by tapping it (this also selects it).
export const expandDir = async (page: Page, dir: string, sample: string) => {
	if (await row(page, sample).waitFor({ state: 'visible', timeout: 1500 }).then(() => true, () => false)) return;
	await page.locator('.dir-row', { hasText: dir }).first().click();
	await expect(row(page, sample)).toBeVisible();
};

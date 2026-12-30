import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { mkdirSync, renameSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { linkTo, waitForMail } from './mails';
import { expandDir, openPanel, row } from './tree';

// TC.WA.51: the whole life of an account on the REAL stack (Tessyn.Web with registration on, the real connector, the Core daemon seeded by
// DaemonHarness). The xUnit side (FullStackAccountTests) is the person's PC: it connects with each link token this test hands over.
const ADMIN_EMAIL = process.env.TESSYN_EMAIL ?? '';
const ADMIN_PASSWORD = process.env.TESSYN_PASSWORD ?? '';
const ADMIN_NOTICES = process.env.TESSYN_NOTICES ?? '';
const TOKENS = process.env.TESSYN_TOKENS ?? '';

const NAME = 'Nora Newcomer';
const EMAIL = 'nora@example.test';
const FIRST_PASSWORD = 'nora has a long first password';
const SECOND_PASSWORD = 'nora has a longer second password';

const SHOTS = 'screenshots';
mkdirSync(SHOTS, { recursive: true });
const shot = (page: Page, name: string) => page.screenshot({ path: `${SHOTS}/fullstack-accounts-${name}.png` });

/** The rename makes the file appear complete. */
const handToDesktop = (name: string, token: string) => {
	const path = join(TOKENS, name);
	writeFileSync(path + '.part', token);
	renameSync(path + '.part', path);
};

const heading = (page: Page, name: string) => page.getByRole('heading', { name, exact: true, level: 1 });

const signIn = async (page: Page, email: string, password: string) => {
	await page.getByLabel('Email').fill(email);
	await page.getByLabel('Password').fill(password);
	await page.getByRole('button', { name: 'Sign in' }).click();
};

const choosePassword = async (page: Page, link: string, password: string) => {
	await page.goto(link);
	await expect(heading(page, 'Choose a password')).toBeVisible();
	// The link is a secret: it must not stay in the address bar.
	const token = link.slice(link.lastIndexOf('/') + 1);
	expect(token.length).toBeGreaterThan(20);
	expect(page.url()).not.toContain(token);
	await page.getByLabel('Password').fill(password);
	await page.getByRole('button', { name: 'Set password' }).click();
};

test('an account from registration to deletion, with its own desktop', async ({ browser }) => {
	const context = await browser.newContext({ permissions: ['clipboard-read', 'clipboard-write'] });
	const person = await context.newPage();
	const admin = await (await browser.newContext()).newPage();
	const errors: string[] = [];
	for (const page of [person, admin]) page.on('pageerror', (e) => errors.push(e.message));

	// ---- register
	await person.goto('/');
	await shot(person, '01-start');
	await person.getByRole('link', { name: 'Create an account' }).click();
	await person.getByLabel('Name').fill(NAME);
	await person.getByLabel('Email').fill(EMAIL);
	await shot(person, '02-register');
	await person.getByRole('button', { name: 'Create account' }).click();
	await expect(heading(person, 'Check your mail')).toBeVisible();

	// ---- confirm the address and choose a password
	const confirm = await waitForMail(EMAIL, 'Confirm your email for Tessyn Web');
	expect(confirm.body).not.toContain(NAME);
	await choosePassword(person, linkTo('#/set-password/', confirm), FIRST_PASSWORD);
	await expect(heading(person, 'Your email is confirmed')).toBeVisible();
	await person.goto('/#/login');
	await signIn(person, EMAIL, FIRST_PASSWORD);
	await expect(person.getByRole('alert')).toHaveText("Your account isn't approved yet. You'll get an email when it is.");
	await shot(person, '03-not-approved');

	// ---- the administrator follows the link in the notice, signs in and lands on the Accounts page
	const notice = await waitForMail(ADMIN_NOTICES, `New Tessyn Web registration: ${EMAIL}`);
	expect(notice.body).toContain(NAME);
	await admin.goto(linkTo('#/admin', notice));
	await signIn(admin, ADMIN_EMAIL, ADMIN_PASSWORD);
	await expect(heading(admin, 'Accounts')).toBeVisible();
	const account = admin.getByTestId('account').filter({ hasText: EMAIL });
	await expect(account).toContainText('Waiting');
	await shot(admin, '04-admin-waiting');
	await account.getByRole('button', { name: /^Approve/ }).click();
	await admin.getByRole('dialog').getByRole('button', { name: 'Approve', exact: true }).click();
	await expect(account).toContainText('Approved');
	await expect(account).toContainText('No desktop');

	// ---- the first sign-in leads to "Connect your desktop"
	await waitForMail(EMAIL, 'Your Tessyn Web account is ready');
	await person.getByRole('button', { name: 'Sign in' }).click();
	await expect(heading(person, 'Connect your desktop')).toBeVisible();
	await expect(person.getByRole('status')).toHaveText('Waiting for your desktop…');
	await person.getByRole('button', { name: 'Create link token' }).click();
	const first = (await person.getByTestId('link-token').textContent()) ?? '';
	await person.getByRole('button', { name: 'Copy link token' }).click();
	await expect.poll(() => person.evaluate(() => navigator.clipboard.readText())).toBe(first);
	await shot(person, '05-connect');
	handToDesktop('first', first);
	await expect(person.getByRole('status')).toHaveText('Connected', { timeout: 20_000 });

	// ---- the sessions of that desktop, and a turn on it
	await person.getByRole('link', { name: 'Open my sessions' }).click();
	await expect(person.locator('.link-dot.on')).toBeVisible();
	await openPanel(person);
	await expandDir(person, 'beta', 'Beta plain');
	await row(person, 'Beta plain').click();
	await expect(person.locator('.topbar .title-btn')).toHaveText('Beta plain');
	await person.getByPlaceholder('Message…').fill('Hello from a new account');
	await person.getByRole('button', { name: 'Send', exact: true }).click();
	await expect(person.locator('.msg.assistant', { hasText: 'Fake reply' })).toBeVisible({ timeout: 30_000 });
	await shot(person, '06-session');

	// ---- the administrator sees that a desktop is connected, and nothing of what is on it
	await admin.reload();
	await expect(account).toContainText('Desktop connected');
	await shot(admin, '07-admin-connected');
	await admin.goto('/#/');
	await expect(admin.locator('.link-dot.off')).toBeVisible();
	await expect(admin.locator('.dir-row')).toHaveCount(0);
	await expect(admin.getByText('Beta plain')).toHaveCount(0);

	// ---- a new link token drops the desktop until it gets the new one
	await person.goto('/#/account');
	const desktop = person.locator('.facts dd').nth(2);
	await expect(desktop).toHaveText('Connected');
	await shot(person, '08-account');
	await person.getByRole('button', { name: 'New link token' }).click();
	await person.getByRole('dialog').getByRole('button', { name: 'Create new token' }).click();
	const second = (await person.getByTestId('link-token').textContent()) ?? '';
	expect(second).not.toBe(first);
	await expect(desktop).toHaveText('Not connected', { timeout: 15_000 });
	handToDesktop('second', second);
	await expect(desktop).toHaveText('Connected', { timeout: 20_000 });

	// ---- a new password signs out, the desktop stays connected
	await person.getByRole('button', { name: 'Change password' }).click();
	const reset = await waitForMail(EMAIL, 'Choose a new password for Tessyn Web');
	await choosePassword(person, linkTo('#/set-password/', reset), SECOND_PASSWORD);
	await expect(heading(person, 'Your password is set')).toBeVisible();
	await waitForMail(EMAIL, 'Your Tessyn Web password was changed');
	await person.goto('/#/account');
	await expect(heading(person, 'Sign in')).toBeVisible();
	await signIn(person, EMAIL, FIRST_PASSWORD);
	await expect(person.getByRole('alert')).toHaveText('Invalid email or password');
	await signIn(person, EMAIL, SECOND_PASSWORD);
	await expect(heading(person, 'Account')).toBeVisible();
	await expect(desktop).toHaveText('Connected');

	// ---- delete the account
	await person.getByLabel('Password').fill(SECOND_PASSWORD);
	await person.getByRole('button', { name: 'Delete account' }).click();
	await expect(person.getByRole('link', { name: 'Create an account' })).toBeVisible();
	// Only what the fresh start writes by itself is there again.
	expect(await person.evaluate(() => Object.keys(localStorage))).not.toContain('tessyn.account');
	await person.goto('/#/login');
	await signIn(person, EMAIL, SECOND_PASSWORD);
	await expect(person.getByRole('alert')).toHaveText('Invalid email or password');
	await admin.goto('/#/admin');
	await expect(heading(admin, 'Accounts')).toBeVisible();
	await expect(admin.getByTestId('account')).toHaveCount(1);

	expect(errors, errors.join('\n')).toEqual([]);
});

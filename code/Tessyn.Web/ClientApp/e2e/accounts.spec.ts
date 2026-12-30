import { expect, test } from '@playwright/test';
import type { Page } from '@playwright/test';
import { expectNoHorizontalOverflow } from './helpers';

// FR.37 in the client, against the mock (src/mock/accounts.ts): who signs in decides what the server answers.

const heading = (page: Page, name: string | RegExp) => page.getByRole('heading', { level: 1, name });
const mock = <T = void>(page: Page, name: string, ...args: unknown[]) =>
	page.evaluate(({ n, a }) => (window as unknown as { __mock: Record<string, (...x: unknown[]) => unknown> }).__mock[n](...a), { n: name, a: args }) as Promise<T>;
const stored = (page: Page) => page.evaluate(() => Object.keys(localStorage).filter((k) => k.startsWith('tessyn.')).sort());

async function signIn(page: Page, email: string, password = 'correct-horse-battery') {
	await page.getByLabel('Email').fill(email);
	await page.getByLabel('Password').fill(password);
	await page.getByRole('button', { name: 'Sign in' }).click();
}

async function openApp(page: Page, email: string, query = '') {
	await page.goto('/' + query);
	await signIn(page, email);
	await expect(page.getByRole('button', { name: 'Menu' })).toBeVisible();
}

async function menu(page: Page, item: RegExp | string) {
	await page.getByRole('button', { name: 'Menu' }).click();
	await page.getByRole('menuitem', { name: item }).click();
}

const fits = (page: Page, step: string) => expectNoHorizontalOverflow(page, `${test.info().project.name} / ${step}`);

test('TC.WA.60 start page, register, check your mail, throttled', async ({ page }) => {
	await page.goto('/?start');
	await expect(heading(page, 'Your Tessyn sessions, on your phone')).toBeFocused();
	await expect(page.getByRole('link', { name: 'Get Tessyn for Windows' })).toHaveAttribute('href', /releases\/latest$/);
	await expect(page.getByRole('contentinfo')).toContainText('not affiliated with Anthropic or OpenAI');
	await expect(page.getByRole('link', { name: 'Contact' })).toBeVisible();
	await fits(page, 'start');

	await page.getByRole('link', { name: 'Create an account' }).click();
	await expect(heading(page, 'Create an account')).toBeFocused();
	await expect(page.locator('h1')).toHaveCount(1);
	await expect(page).toHaveTitle('Create an account · Tessyn');
	await page.getByLabel('Name').fill('Vera Example');
	await page.getByLabel('Email').fill('throttled@example.test');
	await page.getByLabel('Email').press('Enter');
	await expect(page.getByRole('alert')).toHaveText('Too many attempts. Try again in 2 minutes.');
	await page.getByLabel('Email').fill('vera@example.test');
	await page.getByRole('button', { name: 'Create account' }).click();
	await expect(heading(page, 'Check your mail')).toBeFocused();
	await expect(page.getByRole('main')).toContainText('vera@example.test');
	await expect(page.getByRole('main')).toContainText('24 hours');
	await expect(page.getByRole('main')).toContainText('spam folder');
	await fits(page, 'check your mail');
	await page.getByRole('button', { name: 'Use a different address' }).click();
	await expect(page.getByLabel('Email')).toHaveValue('vera@example.test');
});

test('TC.WA.60 closed registration offers no account', async ({ page }) => {
	await page.goto('/?start&registration=closed');
	await expect(page.getByText('Registration is closed at the moment.')).toBeVisible();
	await expect(page.getByRole('link', { name: 'Sign in' })).toBeVisible();
	await expect(page.getByRole('link', { name: 'Create an account' })).toHaveCount(0);
	await page.goto('/?registration=closed#/register');
	await expect(page.getByText('Registration is closed at the moment.')).toBeVisible();
	await expect(page.getByLabel('Name')).toHaveCount(0);
});

test('TC.WA.61 choose a password: the token leaves the address bar, weak, approved, pending', async ({ page }) => {
	await page.goto('/#/set-password/approved-secret-token');
	await expect(heading(page, 'Choose a password')).toBeVisible();
	await expect(page).toHaveURL(/#\/set-password$/);
	await expect(page.getByText('Use at least 12 characters, and not your email address.')).toBeVisible();
	const password = page.getByLabel('Password', { exact: true });
	await expect(password).toHaveAttribute('autocomplete', 'new-password');
	await password.fill('short');
	await expect(password).toHaveAttribute('type', 'password');
	await page.getByRole('button', { name: 'Show' }).click();
	await expect(password).toHaveAttribute('type', 'text');
	await page.getByRole('button', { name: 'Set password' }).click();
	await expect(page.getByRole('alert')).toHaveText('Use at least 12 characters, and not your email address.');
	await fits(page, 'choose password');
	await password.fill('correct-horse-battery');
	await page.getByRole('button', { name: 'Set password' }).click();
	await expect(heading(page, 'Your password is set')).toBeVisible();
	await page.getByRole('link', { name: 'Sign in' }).click();
	await expect(heading(page, 'Sign in')).toBeVisible();

	// A second link in the same tab starts on a fresh form.
	await page.evaluate(() => { window.location.hash = '#/set-password/pending-secret-token'; });
	await page.getByLabel('Password', { exact: true }).fill('correct-horse-battery');
	await page.getByRole('button', { name: 'Set password' }).click();
	await expect(page.getByText("Your email is confirmed. Your account now waits for approval; you'll get an email.")).toBeVisible();
});

test('TC.WA.61 an expired link leads to a new one', async ({ page }) => {
	await page.goto('/#/set-password/expired-token');
	await page.getByLabel('Password', { exact: true }).fill('correct-horse-battery');
	await page.getByRole('button', { name: 'Set password' }).click();
	await expect(page.getByText('This link is no longer valid. Ask for a new one.')).toBeVisible();
	await page.getByRole('link', { name: 'Ask for a new link' }).click();
	await expect(heading(page, 'Forgot password')).toBeVisible();
	await page.getByLabel('Email').fill('nobody@example.test');
	await page.getByRole('button', { name: 'Send the link' }).click();
	await expect(page.getByText('If this address has an account, a link is on its way.')).toBeVisible();
	await fits(page, 'forgot, sent');
});

test('TC.WA.61 signed in, an expired link leads to the account page, which sends a new one', async ({ page }) => {
	await openApp(page, 'vera@example.test');
	await page.evaluate(() => { window.location.hash = '#/set-password/expired-token'; });
	await page.getByLabel('Password', { exact: true }).fill('correct-horse-battery');
	await page.getByRole('button', { name: 'Set password' }).click();
	await page.getByRole('link', { name: 'Ask for a new link' }).click();
	await expect(heading(page, 'Account')).toBeVisible();
	await expect(page.getByRole('button', { name: 'Change password' })).toBeVisible();
});

test('TC.WA.62 sign in: not approved, suspended, wrong password', async ({ page }) => {
	await page.goto('/');
	await expect(page.getByRole('link', { name: 'Forgot password?' })).toBeVisible();
	await expect(page.getByRole('link', { name: 'Create an account' })).toBeVisible();
	await signIn(page, 'pending@example.test');
	await expect(page.getByRole('alert')).toHaveText("Your account isn't approved yet. You'll get an email when it is.");
	await signIn(page, 'suspended@example.test');
	await expect(page.getByRole('alert')).toHaveText('This account is suspended.');
	await signIn(page, 'vera@example.test', 'wrong');
	await expect(page.getByRole('alert')).toHaveText('Invalid email or password');
	await signIn(page, 'vera@example.test', 'throttle');
	await expect(page.getByRole('alert')).toHaveText('Too many failed attempts. Try again in 2 minutes.');
	await expect(page.getByText('choose a new password with “Forgot password?” below')).toBeVisible();
	await fits(page, 'sign in with an error');
	await signIn(page, 'vera@example.test', 'wrong');
	await expect(page.getByRole('alert')).toHaveText('Invalid email or password');
	await expect(page.getByText('choose a new password with')).toHaveCount(0);
});

test('TC.WA.62 the wanted route opens after signing in', async ({ page }) => {
	await page.goto('/#/admin');
	await expect(heading(page, 'Sign in')).toBeVisible();
	await signIn(page, 'admin@example.test');
	await expect(heading(page, 'Accounts')).toBeVisible();
	await expect(page).toHaveURL(/#\/admin$/);
});

test('TC.WA.63 connect desktop: token once, copy, the desktop is noticed', async ({ page }) => {
	await page.addInitScript(() => {
		Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: async (text: string) => { (window as unknown as { copied: string }).copied = text; } } });
	});
	await page.goto('/');
	await signIn(page, 'new@example.test');
	await expect(heading(page, 'Connect your desktop')).toBeFocused();
	for (const words of ['Settings → Web access', 'Enable web access', 'Web server URL', 'Link token', 'Save']) await expect(page.getByRole('main')).toContainText(words);
	await expect(page.getByText('Whoever has this token or your password can control the sessions on your PC.')).toBeVisible();
	await expect(page.getByRole('status')).toHaveText('Waiting for your desktop…');
	await page.getByRole('button', { name: 'Copy web server URL' }).click();
	expect(await page.evaluate(() => (window as unknown as { copied: string }).copied)).toBe('https://tessyn.example.test');

	await page.getByRole('button', { name: 'Create link token' }).click();
	const token = page.getByTestId('link-token');
	await expect(token).toBeVisible();
	await expect(page.getByText('It is shown only once. Copy it now.')).toBeVisible();
	await page.getByRole('button', { name: 'Copy link token' }).click();
	expect(await page.evaluate(() => (window as unknown as { copied: string }).copied)).toBe(await token.textContent());
	await fits(page, 'connect with a token');

	await mock(page, 'connectDesktop');
	await expect(page.getByRole('status')).toHaveText('Connected', { timeout: 10_000 });
	await page.getByRole('link', { name: 'Open my sessions' }).click();
	await expect(page.getByRole('button', { name: 'Menu' })).toBeVisible();
	await page.evaluate(() => { window.location.hash = '#/connect'; });
	await expect(heading(page, 'Connect your desktop')).toBeVisible();
	await expect(token).toHaveCount(0);
});

test('TC.WA.63 "Later" goes to the sessions', async ({ page }) => {
	await page.goto('/');
	await signIn(page, 'new@example.test');
	// The button arrives with the account and moves the link below it: clicking earlier can miss.
	await expect(page.getByRole('button', { name: 'Create link token' })).toBeVisible();
	await page.getByRole('link', { name: 'Later' }).click();
	await expect(page.getByRole('button', { name: 'Menu' })).toBeVisible();
});

test('TC.WA.64 account page: new token with a warning, password link, delete with password', async ({ page }) => {
	await openApp(page, 'vera@example.test');
	await menu(page, /^Account$/);
	await expect(heading(page, 'Account')).toBeVisible();
	await expect(page.getByRole('main')).toContainText('vera@example.test');
	await expect(page.locator('.facts')).toContainText('Connected');
	await expect(page.locator('.facts')).toContainText(/Made \d{4}-\d{2}-\d{2}/);

	await page.getByRole('button', { name: 'New link token' }).click();
	await expect(page.getByRole('dialog')).toContainText('The desktop that uses the old link token is disconnected.');
	await page.getByRole('button', { name: 'Create new token' }).click();
	await expect(page.getByTestId('link-token')).toBeVisible();
	await expect(page.locator('.facts')).toContainText('Not connected');

	await page.getByRole('button', { name: 'Change password' }).click();
	await expect(page.getByRole('status')).toContainText('on its way to vera@example.test');
	await fits(page, 'account');

	await page.getByLabel('Password').fill('wrong');
	await page.getByRole('button', { name: 'Delete account' }).click();
	await expect(page.getByRole('alert')).toHaveText('Invalid email or password');
	await page.getByLabel('Password').fill('correct-horse-battery');
	await page.getByRole('button', { name: 'Delete account' }).click();
	await expect(heading(page, 'Sign in')).toBeVisible();
	// Only what the fresh start writes by itself is there again.
	expect(await stored(page)).not.toContain('tessyn.account');
});

test('TC.WA.64 the administrator cannot delete the own account; log out from the account page', async ({ page }) => {
	await openApp(page, 'admin@example.test');
	await menu(page, /^Account$/);
	await expect(page.getByRole('button', { name: 'Change password' })).toBeVisible();
	await expect(page.getByRole('button', { name: 'Delete account' })).toHaveCount(0);
	await page.getByRole('button', { name: 'Log out' }).click();
	await expect(heading(page, 'Sign in')).toBeVisible();
});

test('TC.WA.65 administration: waiting first, changes with confirmation, a conflict reloads', async ({ page }) => {
	await openApp(page, 'admin@example.test');
	await page.getByRole('button', { name: 'Menu' }).click();
	await expect(page.getByRole('menuitem', { name: /^Accounts/ })).toHaveText('Accounts2');
	await page.getByRole('menuitem', { name: /^Accounts/ }).click();
	await expect(heading(page, 'Accounts')).toBeVisible();
	const lists = page.locator('ul.accounts');
	await expect(lists.first().getByTestId('account')).toHaveCount(2);
	await expect(lists.first()).toContainText('Robin Waiting');
	await fits(page, 'accounts');

	const row = (name: string) => page.getByTestId('account').filter({ hasText: name });
	const confirm = async (button: string, label: string, person: string) => {
		await page.getByRole('button', { name: button }).click();
		await expect(page.getByRole('dialog')).toContainText(person);
		await page.getByRole('dialog').getByRole('button', { name: label, exact: true }).click();
	};
	await confirm('Approve Robin Waiting', 'Approve', 'robin@example.test');
	await expect(row('Robin Waiting')).toContainText('Approved');
	await confirm('Suspend Sam Approved', 'Suspend', 'sam@example.test');
	await expect(row('Sam Approved')).toContainText('Suspended');
	await confirm('Approve again Sam Approved', 'Approve again', 'sam@example.test');
	await expect(row('Sam Approved')).toContainText('Approved');
	await confirm('Delete Max Rejected', 'Delete', 'max@example.test');
	await expect(row('Max Rejected')).toHaveCount(0);
	await expect(row('Ada Administrator').getByRole('button')).toHaveCount(0);

	await page.getByRole('button', { name: 'Reject Kim' }).click();
	await page.getByRole('dialog').getByRole('button', { name: 'Cancel' }).click();
	await expect(row('Kim')).toContainText('Waiting');
	await mock(page, 'decideElsewhere', 'kim');
	await confirm('Reject Kim', 'Reject', 'Kim');
	await expect(page.getByRole('alert')).toHaveText('This account has changed in the meantime. Reload the list.');
	await expect(row('Kim')).toContainText('Rejected');
	await expect(page.getByText('Nobody is waiting.')).toBeVisible();
});

test('TC.WA.65 an administrator who lost the flag leaves the page', async ({ page }) => {
	await openApp(page, 'admin@example.test');
	await menu(page, /^Accounts/);
	await expect(page.getByRole('button', { name: 'Approve Robin Waiting' })).toBeVisible();
	await mock(page, 'demote');
	await page.getByRole('button', { name: 'Approve Robin Waiting' }).click();
	await page.getByRole('dialog').getByRole('button', { name: 'Approve', exact: true }).click();
	await expect(page.getByRole('button', { name: 'Menu' })).toBeVisible();
	await expect(page).not.toHaveURL(/#\/admin/);
});

test('TC.WA.66 another account finds nothing of the first; the same one keeps its settings', async ({ page }) => {
	await openApp(page, 'vera@example.test');
	await page.evaluate(() => localStorage.setItem('tessyn.probe', '1'));
	await page.getByRole('button', { name: 'Sessions', exact: true }).click();
	await page.getByRole('tab', { name: 'Recent' }).click();
	await page.locator('.tab.active .srow').first().click();
	await expect(page).toHaveURL(/#\/s\//);
	await menu(page, 'Log out');

	await signIn(page, 'vera@example.test');
	await expect(page.getByRole('button', { name: 'Menu' })).toBeVisible();
	expect(await stored(page)).toContain('tessyn.probe');

	await page.getByRole('button', { name: 'Sessions', exact: true }).click();
	await page.getByRole('tab', { name: 'Recent' }).click();
	await page.locator('.tab.active .srow').first().click();
	await expect(page).toHaveURL(/#\/s\//);
	const firstSession = new URL(page.url()).hash;
	await menu(page, 'Log out');
	await expect(heading(page, 'Sign in')).toBeVisible();
	// The next person arrives on the address of a session of the first one.
	await page.evaluate((hash) => { window.location.hash = hash; (window as unknown as { inMemory: boolean }).inMemory = true; }, firstSession);
	await signIn(page, 'other@example.test');
	await expect(page.getByText('No session open')).toBeVisible();
	await expect(page).not.toHaveURL(/#\/s\//);
	expect(await stored(page)).not.toContain('tessyn.probe');
	expect(await page.evaluate(() => localStorage.getItem('tessyn.account'))).toBe('other@example.test');
	// The page was loaded anew, so nothing of the first account is left in memory either.
	await expect.poll(() => page.evaluate(() => (window as unknown as { inMemory?: boolean }).inMemory ?? false)).toBe(false);
});

test('TC.WA.67 the notification subscription is sent again after a sign-in and at start', async ({ page }) => {
	await page.goto('/');
	await page.evaluate(() => sessionStorage.removeItem('tessyn.mock.resent'));
	await page.goto('/?push=on');
	await signIn(page, 'vera@example.test');
	await expect.poll(() => mock<number>(page, 'pushResends')).toBe(1);
	await page.reload();
	await expect(page.getByRole('button', { name: 'Menu' })).toBeVisible();
	await expect.poll(() => mock<number>(page, 'pushResends')).toBe(2);
});

test('TC.WA.68 the installed app, signed out, shows sign in instead of the start page', async ({ page }) => {
	await page.addInitScript(() => { Object.defineProperty(navigator, 'standalone', { configurable: true, get: () => true }); });
	await page.goto('/?start');
	await expect(heading(page, 'Sign in')).toBeVisible();
});

test('TC.WA.69 privacy and terms, signed out, with and without operator and contact', async ({ page }) => {
	await page.goto('/?start');
	await page.getByRole('link', { name: 'Privacy' }).click();
	await expect(heading(page, 'Privacy')).toBeFocused();
	await expect(page.getByText('Tessyn Web is operated by Example Operator.')).toBeVisible();
	await expect(page.getByRole('main')).toContainText('Questions, or a copy of your data: help@example.test');
	await fits(page, 'privacy');
	await page.getByRole('link', { name: 'Terms' }).click();
	await expect(heading(page, 'Terms')).toBeVisible();
	await expect(page.getByRole('main')).toContainText('Claude is a trademark of Anthropic.');
	await fits(page, 'terms');

	await page.goto('/?operator=none#/privacy');
	await expect(heading(page, 'Privacy')).toBeVisible();
	await expect(page.getByRole('main')).toContainText('Delete your account');
	await expect(page.getByRole('main')).not.toContainText('operated by');
	await expect(page.getByRole('main')).not.toContainText('Questions, or a copy');
});

test('TC.WA.69 privacy and terms, signed in, lead back to the sessions', async ({ page }) => {
	await openApp(page, 'vera@example.test');
	for (const [hash, name] of [['#/privacy', 'Privacy'], ['#/terms', 'Terms']]) {
		await page.evaluate((h) => { window.location.hash = h; }, hash);
		await expect(heading(page, name)).toBeVisible();
		await page.getByRole('link', { name: '‹ Back to sessions' }).click();
		await expect(page.getByRole('button', { name: 'Menu' })).toBeVisible();
	}
});

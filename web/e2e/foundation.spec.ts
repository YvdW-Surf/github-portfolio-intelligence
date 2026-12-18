import { expect, test, type Browser, type Page } from '@playwright/test';
import { execFileSync } from 'node:child_process';

test.describe.configure({ mode: 'serial' });

const compose = ['compose', '-f', '../compose.yaml', '-f', '../compose.e2e.yaml'];
const environment = { ...process.env, DATABASE_PASSWORD: 'e2e' };
/** Organisations come from GitHub discovery later; until then the test adds them directly. */
const sql = (text: string) => execFileSync('docker', [...compose, 'exec', '-T', 'db', 'psql', '-v', 'ON_ERROR_STOP=1', '-U', 'portfolio', '-d', 'portfolio', '-c', text], { env: environment });

async function signIn(page: Page, login: string) {
  await page.goto('/');
  await page.getByRole('link', { name: 'Sign in with GitHub' }).click();
  await page.getByLabel('Username').fill(login);
  await page.getByRole('button', { name: 'Continue' }).click();
}

async function as(browser: Browser, login: string) {
  const page = await (await browser.newContext()).newPage();
  await signIn(page, login);
  return page;
}

test('the page is refreshed after an update while its assets are cached', async ({ request }) => {
  const page = await request.get('/');
  expect(page.headers()['cache-control']).toBe('no-cache');
  const asset = (await page.text()).match(/\/assets\/[^"]+\.js/)![0];
  expect((await request.get(asset)).headers()['cache-control']).toContain('immutable');
});

test('a stranger is refused', async ({ page }) => {
  await signIn(page, 'stranger');
  await expect(page.getByRole('alert')).toContainText('has no access');
});

test('the first administrator adds a viewer and gives access', async ({ browser }) => {
  sql("insert into organisation (github_id, login) select 'O_1', 'demo-organisation' where not exists (select 1 from organisation)");
  const errors: string[] = [];
  const admin = await (await browser.newContext()).newPage();
  admin.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  await signIn(admin, 'first-admin');
  await admin.getByRole('link', { name: 'Users' }).first().click();
  await admin.getByLabel('GitHub username').fill('viewer-one');
  await admin.getByRole('button', { name: 'Add user' }).click();

  const viewer = await as(browser, 'viewer-one');
  await expect(viewer.getByText('You have no organisations yet')).toBeVisible();
  await expect(viewer.getByRole('link', { name: 'Users' })).toHaveCount(0);

  await admin.getByRole('button', { name: 'Edit viewer-one' }).click();
  await admin.getByLabel('Access to demo-organisation').selectOption('private');
  await admin.getByRole('button', { name: 'Save' }).click();
  await expect(admin.getByRole('cell', { name: 'demo-organisation (with private)' })).toBeVisible();
  await viewer.reload();
  await expect(viewer.getByText('You have access to demo-organisation')).toBeVisible();
  expect(errors).toEqual([]);
});

test('settings are saved, checked and recorded', async ({ browser }) => {
  const admin = await as(browser, 'first-admin');
  await admin.getByRole('link', { name: 'Settings' }).click();
  const critical = admin.getByLabel('Stale repository: critical', { exact: true });
  await critical.fill('3');
  await admin.getByRole('button', { name: 'Save Stale repository: critical' }).click();
  await expect(admin.getByRole('alert')).toContainText('must not come later');
  await critical.fill('9');
  await admin.getByRole('button', { name: 'Save Stale repository: critical' }).click();
  await expect(admin.getByText('Changed. The default value is 7.')).toBeVisible();
  await admin.getByRole('link', { name: 'Audit log' }).click();
  await expect(admin.getByRole('cell', { name: 'Setting changed: stale.criticalMonths' })).toBeVisible();
});

test('removing access ends the session of that user', async ({ browser }) => {
  const viewer = await as(browser, 'viewer-one');
  await expect(viewer.getByRole('heading', { name: 'Portfolio' })).toBeVisible();
  const admin = await as(browser, 'first-admin');
  await admin.getByRole('link', { name: 'Users' }).first().click();
  await admin.getByRole('button', { name: 'Edit viewer-one' }).click();
  await admin.getByLabel('May sign in').uncheck();
  await admin.getByRole('button', { name: 'Save' }).click();
  await expect(admin.getByText('No access (Viewer)')).toBeVisible();
  await viewer.reload();
  await expect(viewer.getByRole('link', { name: 'Sign in with GitHub' })).toBeVisible();
});

test('the menu works on a phone and the theme is remembered', async ({ browser }) => {
  const page = await (await browser.newContext({ viewport: { width: 375, height: 750 } })).newPage();
  await signIn(page, 'first-admin');
  await page.getByRole('button', { name: 'Menu' }).click();
  await page.getByRole('link', { name: 'Repositories' }).click();
  await expect(page.getByRole('heading', { name: 'Repositories' })).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
  await page.getByRole('button', { name: 'Theme' }).click();
  await page.getByRole('menuitem', { name: 'Dark' }).click();
  await page.reload();
  await expect(page.locator('html')).toHaveAttribute('data-mantine-color-scheme', 'dark');
  await page.getByRole('button', { name: 'Account: first-admin' }).click();
  await page.getByRole('menuitem', { name: 'Sign out' }).click();
  await expect(page.getByRole('link', { name: 'Sign in with GitHub' })).toBeVisible();
});

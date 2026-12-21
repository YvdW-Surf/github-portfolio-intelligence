import { readFileSync } from 'node:fs';
import { expect, test, type Browser, type Page } from '@playwright/test';

test.describe.configure({ mode: 'serial' });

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
  const errors: string[] = [];
  const admin = await (await browser.newContext()).newPage();
  admin.on('console', (m) => { if (m.type() === 'error') errors.push(m.text()); });
  await signIn(admin, 'first-admin');
  await admin.getByRole('link', { name: 'Organisations', exact: true }).last().click();
  await expect(admin.getByText('Reading as data-reader')).toBeVisible();
  await admin.getByRole('button', { name: 'Connect demo-organisation' }).click();
  await expect(admin.getByRole('switch', { name: 'demo-organisation is connected' })).toBeChecked();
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

test('a synchronisation fills the pages and a decision on a relationship is kept', async ({ browser }) => {
  const admin = await as(browser, 'first-admin');
  await admin.getByRole('link', { name: 'Users' }).first().click();
  await admin.getByRole('button', { name: 'Edit first-admin' }).click();
  await admin.getByLabel('Access to demo-organisation').selectOption('private');
  await admin.getByRole('button', { name: 'Save' }).click();
  const sync = async () => {
    await admin.getByRole('button', { name: 'Sync now' }).click();
    await expect(admin.getByRole('button', { name: 'Sync now' })).toBeDisabled();
    await expect(admin.getByRole('button', { name: 'Sync now' })).toBeEnabled({ timeout: 20_000 });
    await expect(admin.getByRole('status').first()).toContainText('Updated');
  };
  await sync();

  await admin.getByRole('link', { name: 'Portfolio', exact: true }).click();
  await admin.getByRole('row', { name: /Failing/ }).getByRole('link').click();
  await expect(admin.getByRole('row', { name: /gateway/ })).toContainText('Failing');
  await expect(admin.getByRole('row', { name: /handbook/ })).toHaveCount(0);
  // The health score opens into its calculation; the failing workflow costs its points.
  await admin.getByRole('button', { name: /Health of gateway/ }).click();
  const calculation = admin.getByRole('dialog', { name: 'Health of gateway' });
  await expect(calculation).toContainText(/points earned/);
  await expect(calculation.getByRole('row', { name: /Own workflows passing/ })).toContainText('Not met');
  await admin.keyboard.press('Escape');

  await admin.getByRole('link', { name: 'Projects', exact: true }).click();
  await expect(admin.getByRole('row', { name: /Roadmap/ })).toContainText('To do 1 · Done 0');
  const download = admin.waitForEvent('download');
  await admin.getByRole('button', { name: 'Export CSV' }).click();
  const csv = await download;
  expect(csv.suggestedFilename()).toMatch(/^projects-\d{4}-\d{2}-\d{2}\.csv$/);
  expect(readFileSync(await csv.path(), 'utf8')).toContain('Roadmap');
  await admin.getByRole('link', { name: 'Roadmap' }).click();
  await expect(admin.getByRole('heading', { name: 'Roadmap', level: 1 })).toBeVisible();
  await expect(admin.getByRole('region', { name: 'Cards by status' })).toContainText('To do');

  await admin.getByRole('link', { name: 'Relationships' }).click();
  const suggested = admin.getByRole('row', { name: /handbook/ });
  await expect(suggested).toContainText('Inferred');
  await admin.getByRole('button', { name: 'Reject Roadmap and demo-organisation/handbook' }).click();
  await expect(suggested).toContainText('rejected by hand');
  await sync();
  await expect(suggested).toContainText('Rejected');

  await admin.getByRole('link', { name: 'Flow analytics' }).click();
  await expect(admin.getByText(/left out: a status has no meaning yet/)).toBeVisible();
  // Every figure opens its items, and every item its history.
  await admin.getByRole('link', { name: 'See the items' }).click();
  await admin.getByRole('table').getByRole('link').first().click();
  await expect(admin.getByRole('columnheader', { name: 'Means' }).first()).toBeVisible();
  await expect(admin.getByText('Not mapped').first()).toBeVisible();
  await admin.getByRole('link', { name: 'Flow analytics' }).click();
  await admin.getByRole('link', { name: 'Map the statuses' }).click();
  await admin.getByLabel('Level', { exact: true }).selectOption({ label: 'Organisation: demo-organisation' });
  await admin.getByRole('button', { name: 'Accept' }).first().click();
  await admin.getByRole('button', { name: 'Show the effect' }).click();
  await expect(admin.getByRole('status').filter({ hasText: 'unmapped items 1 → 0' })).toBeVisible();
  await admin.getByRole('button', { name: /^Save/ }).click();
  await expect(admin.getByText('Set on this level')).toBeVisible();
  await admin.getByRole('link', { name: 'Flow analytics' }).click();
  await expect(admin.getByText('In progress', { exact: true })).toBeVisible();
  await expect(admin.getByText(/left out: a status has no meaning yet/)).toHaveCount(0);

  const viewer = await as(browser, 'viewer-one');
  await viewer.getByRole('link', { name: 'Relationships' }).click();
  await expect(viewer.getByRole('row', { name: /handbook/ })).toBeVisible();
  await expect(viewer.getByRole('button', { name: /Reject|Undo|Sync now/ })).toHaveCount(0);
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
  await page.getByRole('link', { name: 'Repositories' }).first().click();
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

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
  const map = admin.getByRole('region', { name: 'Map' });
  await map.getByRole('link', { name: /^Roadmap/ }).click();
  await expect(admin).toHaveURL(/project=\d+/);
  await expect(admin.getByRole('region', { name: 'Details' })).toContainText('Suggested repositories (1)');
  // A line opens too. The page is wide enough for lines between the columns.
  await admin.locator('.map-hit').first().click({ force: true });
  await expect(admin.getByRole('region', { name: 'Details' })).toContainText('Why:');
  await admin.goBack();
  await expect(admin.getByRole('region', { name: 'Details' }).getByRole('heading', { name: 'Roadmap' })).toBeVisible();
  await admin.getByText('Table', { exact: true }).click();
  const suggested = admin.getByRole('row', { name: /handbook/ });
  await expect(suggested).toContainText('Suggested');
  await admin.getByRole('button', { name: 'Reject Roadmap and demo-organisation/handbook' }).click();
  await expect(suggested).toContainText('rejected by hand');
  await sync();
  await expect(suggested).toContainText('Rejected');

  await admin.getByRole('link', { name: 'Ticket tree' }).click();
  await admin.getByRole('link', { name: /First ticket.*0 of 1 done/ }).click();
  await admin.getByRole('group', { name: 'demo-organisation/handbook' }).getByRole('link', { name: /Write it down/ }).click();
  await expect(admin.getByRole('region', { name: 'Details' })).toContainText('Not on a board');
  await admin.goBack();
  await expect(admin.getByRole('region', { name: 'Details' }).getByRole('heading', { name: 'First ticket' })).toBeVisible();
  await admin.getByRole('region', { name: 'Details' }).getByRole('link', { name: 'Timeline' }).click();
  const timeline = admin.getByRole('region', { name: 'Timeline' });
  await expect(timeline.getByRole('listitem')).toHaveText([/First ticket/, /Write it down/]);
  await admin.getByRole('combobox', { name: 'Add a ticket' }).fill('handbook#2');
  await admin.getByRole('option', { name: /Tell everyone/ }).click();
  await expect(timeline.getByRole('listitem')).toHaveCount(3);
  await admin.getByText('Weeks', { exact: true }).click();
  await expect(timeline.getByText(/^Week \d+/)).toHaveCount(12);
  await admin.getByRole('link', { name: 'Missing links' }).click();
  await expect(admin.getByRole('row', { name: /First ticket.*In its checklist.*Tell everyone/ })).toBeVisible();
  await expect(admin.getByRole('region', { name: /without the type/ })).toContainText('First ticket');
  await admin.getByRole('button', { name: 'Not a link: First ticket and Tell everyone' }).click();
  await expect(admin.getByRole('row', { name: /Tell everyone/ })).toHaveCount(0);
  await admin.getByLabel('Dismissed too (1)').check();
  await admin.getByRole('button', { name: 'Undo for First ticket and Tell everyone' }).click();
  await expect(admin.getByRole('button', { name: 'Not a link: First ticket and Tell everyone' })).toBeVisible();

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
  await expect(viewer.getByRole('link', { name: /^Roadmap/ })).toBeVisible();
  await viewer.getByText('Table', { exact: true }).click();
  await expect(viewer.getByRole('row', { name: /handbook/ })).toBeVisible();
  await expect(viewer.getByRole('button', { name: /Reject|Undo|Sync now/ })).toHaveCount(0);
});

test('columns sort and filter with the mouse, the keyboard and on a phone', async ({ browser }) => {
  const admin = await as(browser, 'first-admin');
  await admin.getByRole('link', { name: 'Repositories' }).first().click();
  const names = (page: Page) => page.getByRole('row').getByRole('link').filter({ hasText: /^[a-z]/ });
  await expect(names(admin).first()).toBeVisible();
  const before = await names(admin).allTextContents();
  await admin.getByRole('button', { name: 'Repository', exact: true }).focus();
  await admin.keyboard.press('Enter');
  await expect(admin.getByRole('columnheader', { name: 'Repository' })).toHaveAttribute('aria-sort', 'ascending');
  await admin.keyboard.press('Enter');
  await expect(names(admin)).toHaveText([...before].sort().reverse());
  await admin.getByRole('button', { name: 'CI', exact: true }).click();
  await admin.getByRole('button', { name: 'Repository', exact: true }).click({ modifiers: ['Shift'] });
  await expect(admin).toHaveURL(/sort=ci%2Crepository/);
  await admin.getByRole('button', { name: 'Filter and sort: CI' }).click();
  await admin.getByRole('checkbox', { name: 'Failing' }).check();
  await expect(names(admin)).toHaveText(['gateway']);
  // The address carries it all.
  await admin.reload();
  await expect(names(admin)).toHaveText(['gateway']);
  await admin.getByRole('button', { name: 'Clear all' }).click();
  await expect(names(admin)).toHaveText(before);
  await admin.getByLabel('Search').pressSequentially('gateway failing', { delay: 5 });
  await expect(admin.getByLabel('Search')).toHaveValue('gateway failing');
  await expect(names(admin)).toHaveText(['gateway']);

  const phone = await (await browser.newContext({ viewport: { width: 375, height: 750 }, hasTouch: true })).newPage();
  await signIn(phone, 'first-admin');
  await expect(phone.getByRole('heading', { name: 'Portfolio' })).toBeVisible();
  await phone.goto('/repositories?sort=ci');
  await phone.getByRole('button', { name: 'Filter and sort: Repository' }).tap();
  await phone.getByRole('button', { name: 'Down', exact: true }).tap();
  await expect(phone).toHaveURL(/sort=ci%2C-repository/);
  await phone.getByLabel('Repository contains').fill('hand');
  await expect(names(phone)).toHaveText(['handbook']);
  expect(await phone.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
});

test('the sprint report follows the iterations of the board', async ({ browser }) => {
  const admin = await as(browser, 'first-admin');
  await admin.getByRole('link', { name: 'Sprint report' }).click();
  await expect(admin.getByRole('heading', { name: 'Sprint report' })).toBeVisible();
  await expect(admin.getByLabel('Sprint', { exact: true }).locator('option:checked')).toHaveText('Sprint 2 (running)');
  await admin.getByLabel('Sprint', { exact: true }).selectOption('Sprint 1');
  await expect(admin).toHaveURL(/sprint=\d{4}-\d\d-\d\d/);
  await expect(admin.getByText('No column on this board counts as delivered')).toBeVisible();
  // The menu slides away after the change of size. Until then the page can be too wide, with the wider fonts of some systems.
  await admin.setViewportSize({ width: 375, height: 750 });
  await expect.poll(() => admin.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
});

test('the pages for changes and data quality open, and other weeks can be chosen', async ({ browser }) => {
  const admin = await as(browser, 'first-admin');
  await expect(admin.getByRole('region', { name: 'What changed last week' }).getByRole('link', { name: /^Delivered/ })).toBeVisible();
  await admin.getByRole('link', { name: 'What changed', exact: true }).click();
  await expect(admin.getByRole('button', { name: 'Week after' })).toBeEnabled();
  await admin.getByRole('button', { name: 'Week after' }).click();
  await expect(admin.getByRole('button', { name: 'Week after' })).toBeDisabled();
  await expect(admin.getByRole('heading', { name: /\(until now\)/ })).toBeVisible();
  await expect(admin).toHaveURL(/week=\d{4}-\d\d-\d\d/);
  await admin.getByRole('link', { name: 'Data quality' }).click();
  await expect(admin.getByRole('heading', { name: 'Data quality', level: 1 })).toBeVisible();
  await expect(admin.getByRole('alert')).toHaveCount(0);
  await admin.setViewportSize({ width: 375, height: 750 });
  await expect.poll(() => admin.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);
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
  await admin.getByLabel('What').selectOption('User added');
  await expect(admin.getByRole('cell', { name: 'Setting changed: stale.criticalMonths' })).toHaveCount(0);
  await expect(admin.getByRole('cell', { name: 'User added: viewer-one' })).toBeVisible();
});

test('a viewer can be limited to selected projects', async ({ browser }) => {
  const admin = await as(browser, 'first-admin');
  await admin.getByRole('link', { name: 'Users' }).first().click();
  await admin.getByRole('button', { name: 'Edit viewer-one' }).click();
  await admin.getByLabel('Access to demo-organisation').selectOption('selected');
  await admin.getByRole('button', { name: 'Save' }).click();
  await expect(admin.getByText('Choose at least one project')).toBeVisible();
  await admin.getByRole('group', { name: 'Projects of demo-organisation' }).getByLabel('Roadmap').check();
  await admin.getByRole('button', { name: 'Save' }).click();
  await expect(admin.getByRole('cell', { name: 'demo-organisation: 1 of 1 projects' })).toBeVisible();

  const viewer = await as(browser, 'viewer-one');
  await viewer.getByRole('link', { name: 'Projects', exact: true }).click();
  await expect(viewer.getByRole('row', { name: /Roadmap/ })).toBeVisible();
  await viewer.getByRole('link', { name: 'Repositories', exact: true }).click();
  await expect(viewer.getByRole('row', { name: /gateway/ })).toBeVisible();
  // Its suggested link was rejected, so it does not belong to the project.
  await expect(viewer.getByRole('row', { name: /handbook/ })).toHaveCount(0);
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

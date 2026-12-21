import { MantineProvider } from '@mantine/core';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { beforeEach, expect, test, vi } from 'vitest';
import { App } from './App';

let routes: Record<string, { status?: number; body: unknown }>;
let requests: Request[];

beforeEach(() => {
  requests = [];
  routes = { 'GET /api/organisations': { body: [] }, 'GET /api/admin/organisations': { body: [] }, 'GET /api/sync': { body: { isConfigured: true, latest: null, dataFrom: null, neverComplete: 0 } } };
  vi.stubGlobal('fetch', async (request: Request) => {
    requests.push(request.clone());
    const reply = routes[`${request.method} ${new URL(request.url).pathname}`] ?? { status: 404, body: { title: 'Not found.' } };
    return new Response(JSON.stringify(reply.body), { status: reply.status ?? 200, headers: { 'content-type': 'application/json' } });
  });
});

const session = (role?: string, signInConfigured = true) => { routes['GET /api/session'] = { body: { signInConfigured, user: role ? { id: 1, login: 'sam', role } : null, csrfToken: 'token-1' } }; };
const open = (path = '/') => render(
  <MantineProvider env="test">
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}><MemoryRouter initialEntries={[path]}><App /></MemoryRouter></QueryClientProvider>
  </MantineProvider>,
);

test('visitors can sign in and learn why they were refused', async () => {
  session();
  open('/?signin=denied');
  expect((await screen.findByRole('link', { name: 'Sign in with GitHub' })).getAttribute('href')).toBe('/auth/login');
  expect(screen.getByRole('alert').textContent).toContain('has no access');
});

test('missing sign-in settings are explained instead of showing a dead button', async () => {
  session(undefined, false);
  open();
  expect(await screen.findByText('Sign-in is not set up yet')).toBeTruthy();
  expect(screen.queryByRole('link', { name: 'Sign in with GitHub' })).toBeNull();
});

test('viewers do not see administration, also not through its address', async () => {
  session('Viewer');
  open('/admin/users');
  expect(await screen.findByRole('heading', { name: 'Portfolio' })).toBeTruthy();
  expect(screen.queryByText('Administration')).toBeNull();
  expect(await screen.findByText(/Ask an administrator/)).toBeTruthy();
});

test('adding a user sends the security token and shows the server message on failure', async () => {
  session('Administrator');
  routes['GET /api/admin/users'] = { body: [{ id: 1, login: 'sam', role: 'Administrator', isActive: true, lastSignInAt: null, access: [] }] };
  routes['POST /api/admin/users'] = { status: 400, body: { title: 'GitHub has no user named nobody.' } };
  open('/admin/users');
  await userEvent.type(await screen.findByLabelText(/GitHub username/), 'nobody');
  await userEvent.click(screen.getByRole('button', { name: 'Add user' }));
  expect(await screen.findByText('GitHub has no user named nobody.')).toBeTruthy();
  const post = requests.find((r) => r.method === 'POST')!;
  expect(post.headers.get('X-CSRF-TOKEN')).toBe('token-1');
  expect(await post.json()).toEqual({ login: 'nobody', role: 'Viewer' });
});

test('a user added while the list is still loading appears in it', async () => {
  session('Administrator');
  const user = (id: number, login: string) => ({ id, login, role: 'Viewer', isActive: true, lastSignInAt: null, access: [] });
  let answerFirst = () => {};
  const first = new Promise<void>((resolve) => { answerFirst = resolve; });
  let lists = 0;
  const reply = globalThis.fetch;
  vi.stubGlobal('fetch', async (request: Request) => {
    if (request.method !== 'GET' || !request.url.endsWith('/api/admin/users') || lists++ > 0) return reply(request);
    await first;
    return new Response(JSON.stringify([user(1, 'sam')]), { headers: { 'content-type': 'application/json' } });
  });
  routes['GET /api/admin/users'] = { body: [user(1, 'sam'), user(2, 'robin')] };
  routes['POST /api/admin/users'] = { body: user(2, 'robin') };
  open('/admin/users');
  await userEvent.type(await screen.findByLabelText(/GitHub username/), 'robin');
  await userEvent.click(screen.getByRole('button', { name: 'Add user' }));
  await new Promise((resolve) => setTimeout(resolve, 100));
  answerFirst();
  expect(await screen.findByRole('button', { name: 'Edit robin' })).toBeTruthy();
});

test('a server error shows its reference and can be retried', async () => {
  session('Administrator');
  routes['GET /api/admin/users'] = { status: 500, body: { title: 'Something went wrong.', reference: 'abc-123' } };
  open('/admin/users');
  expect(await screen.findByText('Reference: abc-123')).toBeTruthy();
  routes['GET /api/admin/users'] = { body: [{ id: 2, login: 'robin', role: 'Viewer', isActive: true, lastSignInAt: null, access: [] }] };
  await userEvent.click(screen.getByRole('button', { name: 'Try again' }));
  expect(await screen.findByText('robin')).toBeTruthy();
});

const organisation = { id: 1, login: 'acme', lastSuccessfulSync: '2026-12-01T09:00:00Z', isConnected: true, countsInTotals: true };
const repository = { id: 1, organisation: 'acme', name: 'api', description: null, url: 'https://github.test/api', isPrivate: false, language: 'C#', role: 'Code', isArchived: false, isEmpty: false, lastCommitAt: '2026-12-01T09:00:00Z',
  lastHumanCommitAt: null, openIssues: 1, openPullRequests: 0, latestRelease: null, latestReleaseAt: null, latestTag: 'v9', ci: 'Failing', projects: 0, missingSince: null };

test('filters come from the address and missing information is named, not left blank', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/repositories'] = { body: [repository, { ...repository, id: 2, name: 'copy', role: 'Fork' }, { ...repository, id: 3, name: 'web', ci: 'Passing' }] };
  open('/repositories?scope=counted&ci=Failing');
  const row = await screen.findByRole('row', { name: /api/ });
  expect(row.textContent).toContain('Only bots recently');
  expect(row.textContent).toContain('latest tag: v9');
  expect(screen.getByText('1 of 3 repositories')).toBeTruthy();
  await userEvent.selectOptions(screen.getByLabelText('Show'), '');
  await userEvent.selectOptions(screen.getByLabelText('CI state'), '');
  expect(screen.getByText('3 of 3 repositories')).toBeTruthy();
});

test('a failed update keeps the old data in view and says so', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/repositories'] = { body: [repository] };
  routes['GET /api/sync'] = { body: { isConfigured: true, latest: { id: 1, state: 'Failed', kind: 'Manual', isFull: false, createdAt: '2026-12-02T09:00:00Z', finishedAt: '2026-12-02T09:01:00Z', waitingUntil: null, organisations: 0, requests: 3, messages: [], hiddenMessages: 0 }, dataFrom: null, neverComplete: 0 } };
  open('/repositories');
  expect(await screen.findByText(/failed. The data below is older/)).toBeTruthy();
  expect(await screen.findByRole('row', { name: /api/ })).toBeTruthy();
  expect(screen.queryByRole('button', { name: 'Sync now' })).toBeNull();
});

test('figures from an organisation that was not read for a while are pointed out', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/repositories'] = { body: [repository] };
  routes['GET /api/sync'] = { body: { isConfigured: true, latest: { id: 2, state: 'CompletedWithErrors', kind: 'Daily', isFull: false, createdAt: '2026-12-20T05:00:00Z', finishedAt: '2026-12-20T05:05:00Z', waitingUntil: null, organisations: 1, requests: 30, messages: [], hiddenMessages: 0 }, dataFrom: '2026-12-01T05:00:00Z', neverComplete: 0 } };
  open('/repositories');
  expect(await screen.findByText(/Some figures are from/)).toBeTruthy();
});

test('an organisation that was never read completely is pointed out once the run is over', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/repositories'] = { body: [repository] };
  routes['GET /api/sync'] = { body: { isConfigured: true, latest: { id: 2, state: 'CompletedWithErrors', kind: 'Startup', isFull: true, createdAt: '2026-12-20T05:00:00Z', finishedAt: '2026-12-20T05:05:00Z', waitingUntil: null, organisations: 1, requests: 30, messages: [], hiddenMessages: 0 }, dataFrom: null, neverComplete: 1 } };
  open('/repositories');
  expect(await screen.findByText(/One organisation has never been read completely/)).toBeTruthy();
});

const stats = (median: number | null, count: number) => ({ count, median, average: median, p85: null, p95: null });
const coverage = (used: number, total: number) => ({ used, total, reasons: {}, share: total ? used / total : null });
const flow = {
  from: '2026-09-28', to: '2026-12-21', isProjectLevel: false,
  report: {
    throughput: [{ week: '2026-12-07', count: 3, inBulk: 0 }, { week: '2026-12-14', count: 12, inBulk: 10 }], completed: 15,
    cycleTime: stats(9.2, 15), cycleCoverage: coverage(9, 15), cycleQuality: 'Incomplete', leadTime: stats(20, 15), leadCoverage: coverage(15, 15), leadQuality: 'GitHubHistory',
    inProgress: 4, wipPerWeek: [{ week: '2026-12-07', count: 5, inBulk: 0 }, { week: '2026-12-14', count: 4, inBulk: 0 }], age: stats(null, 4),
    blocked: 1, blockedDays: 6, workTypes: { Bug: 5, Unclassified: 10 }, flowEfficiency: 0.4, efficiencyCoverage: coverage(6, 15),
    unmapped: 2, unmappedStatuses: { Parking: 2 }, excluded: 0,
  },
};

test('flow figures show coverage and quality, name unmapped statuses and open the items behind them', async () => {
  session('Editor');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/projects'] = { body: [] };
  routes['GET /api/flow'] = { body: flow };
  open('/flow');
  // The decimal mark follows the computer's language.
  expect(await screen.findByText(/^9[.,]2 days$/)).toBeTruthy();
  expect(screen.getByText(/From 60% of items · Incomplete/)).toBeTruthy();
  expect(screen.getByText(/Parking \(2\)/)).toBeTruthy();
  expect(screen.getByRole('link', { name: 'Map the statuses' }).getAttribute('href')).toBe('/configuration');
  expect(screen.getByRole('link', { name: /Median cycle time/ }).getAttribute('href')).toBe('/flow/items?metric=CycleTime');
  expect(screen.getByText(/Hatched: completed in a bulk change/)).toBeTruthy();
  expect(screen.getByRole('link', { name: 'Configuration' })).toBeTruthy();
});

test('viewers see flow figures but no configuration', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/projects'] = { body: [] };
  routes['GET /api/flow'] = { body: flow };
  open('/configuration');
  expect(await screen.findByRole('heading', { name: 'Portfolio' })).toBeTruthy();
  expect(screen.queryByRole('link', { name: 'Configuration' })).toBeNull();
});

test('a status mapping shows its effect before it is saved', async () => {
  session('Editor');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/projects'] = { body: [] };
  routes['GET /api/rules'] = { body: [] };
  const row = { key: 'delivered', names: ['Delivered'], isOnBoard: true, items: 24, own: null, inherited: null, inheritedFrom: null, suggestion: { category: 'Wip', activity: 'Waiting' } };
  routes['GET /api/statuses'] = { body: { level: 'Organisation', organisationId: 1, projectId: null, title: 'acme', canEdit: true, needsDecision: 1, statuses: [row] } };
  routes['POST /api/statuses/preview'] = { body: { before: { completed: 10, medianCycleDays: null, cycleCoverage: null, unmapped: 24 }, after: { completed: 10, medianCycleDays: 12.8, cycleCoverage: 0.8, unmapped: 0 } } };
  routes['PUT /api/statuses'] = { body: { ...routes['GET /api/statuses'].body as object, needsDecision: 0, statuses: [{ ...row, own: { category: 'Wip', activity: 'Waiting' } }] } };
  open('/configuration?level=organisation:1');
  expect(await screen.findByText(/1 status needs a decision/)).toBeTruthy();
  await userEvent.click(screen.getByRole('button', { name: 'Accept' }));
  await userEvent.click(screen.getByRole('button', { name: 'Show the effect' }));
  expect(await screen.findByText(/unmapped items 24 → 0/)).toBeTruthy();
  // After saving, the page reads the statuses again.
  routes['GET /api/statuses'] = routes['PUT /api/statuses'];
  await userEvent.click(screen.getByRole('button', { name: 'Save 1 change' }));
  const put = requests.find((r) => r.method === 'PUT')!;
  expect(await put.json()).toEqual({ organisationId: 1, projectId: null, changes: [{ statusKey: 'delivered', category: 'Wip', activity: 'Waiting' }] });
  expect(await screen.findByText('Set on this level')).toBeTruthy();
});

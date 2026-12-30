import { MantineProvider } from '@mantine/core';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router';
import { beforeEach, expect, test, vi } from 'vitest';
import { App } from './App';

let routes: Record<string, { status?: number; body: unknown }>;
let requests: Request[];

beforeEach(() => {
  requests = [];
  routes = { 'GET /api/organisations': { body: [] }, 'GET /api/admin/organisations': { body: [] }, 'GET /api/admin/projects': { body: [] }, 'GET /api/sync': { body: { isConfigured: true, latest: null, dataFrom: null, neverComplete: 0 } } };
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
  lastHumanCommitAt: null, openIssues: 1, openPullRequests: 0, latestRelease: null, latestReleaseAt: null, latestTag: 'v9', ci: 'Failing', projects: 0, missingSince: null, topics: [] as string[] };

test('an administrator chooses the projects a user may see', async () => {
  session('Administrator');
  const project = (id: number, title: string, other = {}) => ({ id, organisationId: 1, number: id, title, isPrivate: false, isClosed: false, isMissing: false, ...other });
  routes['GET /api/admin/organisations'] = { body: [organisation] };
  routes['GET /api/admin/projects'] = { body: [project(4, 'Alpha'), project(12, 'Beta', { isPrivate: true }), project(6, 'Gamma', { isMissing: true }), project(7, 'Delta', { isClosed: true }), ...[20, 21, 22, 23, 24].map((n) => project(n, `Team ${n}`)), { ...project(30, 'Elsewhere'), organisationId: 2 }] };
  routes['GET /api/admin/users'] = { body: [{ id: 2, login: 'robin', role: 'Viewer', isActive: true, lastSignInAt: null, access: [{ organisationId: 1, includePrivate: false, projects: [4] }] }] };
  routes['PUT /api/admin/users/2/access'] = { status: 400, body: { title: 'Refused for this test.' } };
  open('/admin/users');
  expect(await screen.findByText('acme: 1 of 8 projects')).toBeTruthy();
  await userEvent.click(screen.getByRole('button', { name: 'Edit robin' }));
  const choice = within(await screen.findByRole('group', { name: 'Projects of acme' }));
  expect((choice.getByLabelText('Alpha') as HTMLInputElement).checked).toBe(true);
  expect(choice.getByLabelText('Delta (closed)')).toBeTruthy();
  // Not a project of another organisation, nor one that left GitHub.
  expect(choice.queryByLabelText(/Elsewhere|Gamma/)).toBeNull();
  await userEvent.type(choice.getByLabelText('Find a project of acme'), 'private');
  expect(choice.getAllByRole('checkbox')).toHaveLength(1);
  await userEvent.click(choice.getByLabelText('Beta (private)'));
  // Looking at another level does not lose the choice, also not of projects the search hides.
  await userEvent.selectOptions(screen.getByLabelText('Access to acme'), 'private');
  expect(screen.queryByRole('group', { name: 'Projects of acme' })).toBeNull();
  await userEvent.selectOptions(screen.getByLabelText('Access to acme'), 'selected');
  await userEvent.click(screen.getByRole('button', { name: 'Save' }));
  expect(await screen.findByText('Refused for this test.')).toBeTruthy();
  expect(await requests.find((r) => r.method === 'PUT')!.json()).toEqual({ access: [{ organisationId: 1, includePrivate: false, projects: [4, 12] }] });
});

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
  await userEvent.click(screen.getByRole('button', { name: 'Remove: CI: Failing' }));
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
  from: '2026-09-28', to: '2026-12-21', isProjectLevel: false, previousFrom: '2026-07-06', previousTo: '2026-09-27',
  previous: { completed: 10, medianCycleDays: 11.2, cycleCoverage: 0.5, unmapped: 0 },
  report: {
    throughput: [{ week: '2026-12-07', count: 3, inBulk: 0 }, { week: '2026-12-14', count: 12, inBulk: 10 }], completed: 15, completionUnknown: 4,
    cycleTime: stats(9.2, 15), cycleCoverage: coverage(9, 15), cycleQuality: 'Incomplete', leadTime: stats(20, 15), leadCoverage: coverage(15, 15), leadQuality: 'GitHubHistory',
    inProgress: 4, wipPerWeek: [{ week: '2026-12-07', count: 5, inBulk: 0 }, { week: '2026-12-14', count: 4, inBulk: 0 }], age: stats(null, 4),
    blocked: 1, blockedDays: 6, workTypes: { Bug: 5, Unclassified: 10 }, flowEfficiency: 0.4, efficiencyCoverage: coverage(6, 15),
    unmapped: 2, unmappedStatuses: { Parking: 2 }, excluded: 0,
    cycleTrend: [{ week: '2026-12-07', median: null, count: 3 }, { week: '2026-12-14', median: 9.2, count: 12 }], ageing: 2, ageingLimit: 30,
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
  expect(screen.getByText('and 4 found done, with no known date')).toBeTruthy();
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
  expect(await put.json()).toEqual({ organisationId: 1, projectId: null, changes: [{ statusKey: 'delivered', category: 'Wip', activity: 'Waiting', afterDevelopment: null }] });
  expect(await screen.findByText('Set on this level')).toBeTruthy();
});

const line = (indicator: string, result: string, weight: number, points: number | null, explanation = '') => ({ indicator, result, weight, points, explanation });
const health = (repositoryId: number, score: number | null, extra: object = {}) => ({
  repositoryId, role: 'Code', roleSetByHand: false, score, isIncomplete: false, noScore: null, earned: 60, possible: 100, warningMonths: 5, criticalMonths: 7,
  lines: [line('RecentCommit', 'Partly', 40, 20, 'Last commit on the default branch: 2026-06-01. Older than 5 months, so half the points.'), line('CiPassing', 'Met', 30, 30),
    line('RecentSuccessfulRun', 'Unknown', 20, null), line('RelatedToProject', 'Met', 10, 10), line('ReleaseAvailable', 'Off', 10, null)], ...extra,
});

test('a health score opens into its calculation, and an editor can change the kind of repository', async () => {
  session('Editor');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/repositories'] = { body: [repository, { ...repository, id: 3, name: 'web' }] };
  routes['GET /api/repository-health'] = { body: [health(1, 60, { isIncomplete: true }), health(3, 90)] };
  routes['PUT /api/repositories/1/role'] = { body: health(1, null, { role: 'Planning', roleSetByHand: true }) };
  open('/repositories?health=NeedsCare');
  expect(await screen.findByText('1 of 2 repositories')).toBeTruthy();
  await userEvent.click(screen.getByRole('button', { name: /Health of api: 60/ }));
  expect(await screen.findByText(/60 points earned/)).toBeTruthy();
  expect(screen.getByText(/so half the points/)).toBeTruthy();
  expect(screen.getByText(/left out rather than counted as failures/)).toBeTruthy();
  expect(screen.getByText('20 of 40')).toBeTruthy();
  await userEvent.selectOptions(screen.getByLabelText('Kind of repository'), 'Planning');
  const put = requests.find((r) => r.method === 'PUT')!;
  expect(await put.json()).toEqual({ role: 'Planning' });
});

test('a health weight is saved on the chosen level and can be restored', async () => {
  session('Editor');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/projects'] = { body: [] };
  routes['GET /api/rules'] = { body: [] };
  routes['GET /api/statuses'] = { body: { level: 'Organisation', organisationId: 1, projectId: null, title: 'acme', canEdit: true, needsDecision: 0, statuses: [] } };
  const release = { role: 'Code', indicator: 'ReleaseAvailable', own: null, inherited: { weight: 10, isEnabled: false } };
  routes['GET /api/repository-health/weights'] = { body: { organisationId: 1, title: 'acme', canEdit: true, weights: [release] } };
  routes['PUT /api/repository-health/weights'] = { body: { organisationId: 1, title: 'acme', canEdit: true, weights: [{ ...release, own: { weight: 10, isEnabled: true } }] } };
  open('/configuration?level=organisation:1');
  const counts = await screen.findByLabelText('Code: Release available counts');
  // After saving, the page reads the weights again.
  routes['GET /api/repository-health/weights'] = routes['PUT /api/repository-health/weights'];
  await userEvent.click(counts);
  const put = requests.find((r) => r.method === 'PUT')!;
  expect(await put.json()).toEqual({ organisationId: 1, role: 'Code', indicator: 'ReleaseAvailable', weight: 10, isEnabled: true });
  expect(await screen.findByRole('button', { name: 'Restore' })).toBeTruthy();
});

test('the portfolio page says where to look, compares with the period before, and can be arranged', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/projects'] = { body: [] };
  routes['GET /api/flow'] = { body: flow };
  routes['GET /api/repositories'] = { body: [repository, { ...repository, id: 3, name: 'web', ci: 'Passing' }] };
  routes['GET /api/relationships'] = { body: [] };
  routes['GET /api/repository-health'] = { body: [health(1, 30), health(3, 90)] };
  routes['GET /api/overview'] = { body: { projects: 2, repositories: 2, openIssues: 5, openPullRequests: 1, ci: [], notCounted: { organisations: [], forks: 1, archived: 0, missing: 0 } } };
  routes['GET /api/layout'] = { body: { widgets: [] } };
  routes['GET /api/views'] = { body: [] };
  routes['PUT /api/layout'] = { body: { widgets: [] } };
  routes['GET /api/changes'] = { body: changesView('2026-12-14') };
  open('/');
  const attention = await screen.findByRole('region', { name: 'Needs attention' });
  expect(attention.textContent).toContain('2 items in progress longer than 85% of completed work took');
  expect(attention.textContent).toContain('1 repository with failing CI');
  expect(await within(attention).findByText('1 repository in poor health')).toBeTruthy();
  expect(screen.getByRole('link', { name: /2 items in progress/ }).getAttribute('href')).toBe('/flow/items?metric=Ageing');
  expect(screen.getByText(/^Up 5 items from the period before.*and 4 found done/)).toBeTruthy();
  expect((await screen.findByRole('link', { name: /^See the cards of / })).getAttribute('href')).toBe('/changes?week=2026-12-14');
  expect(screen.getByText(/Whole portfolio: /).textContent).toContain('Not counted: 1 fork.');
  expect(screen.getByText(/too few for a median|Median days from first WIP/)).toBeTruthy();

  await userEvent.click(screen.getByRole('button', { name: 'Arrange' }));
  await userEvent.click(screen.getByRole('button', { name: 'Move CI state up' }));
  await userEvent.click(screen.getByRole('button', { name: 'Hide Needs attention' }));
  await userEvent.click(screen.getByRole('button', { name: 'Save layout' }));
  const put = requests.find((r) => r.method === 'PUT')!;
  const { widgets } = await put.json() as { widgets: { key: string; hidden: boolean }[] };
  expect(widgets.map((w) => w.key)).toEqual(['attention', 'changes', 'figures', 'throughput', 'wip', 'cycle', 'types', 'ci', 'health']);
  expect(widgets[0]).toEqual({ key: 'attention', hidden: true });
});

test('a view saves the page with its filters, and opens it again', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/repositories'] = { body: [repository] };
  routes['GET /api/repository-health'] = { body: [] };
  routes['GET /api/views'] = { body: [] };
  routes['POST /api/views'] = { body: [{ id: 4, name: 'Failing CI', page: '/repositories', query: 'ci=Failing' }] };
  open('/repositories?ci=Failing');
  await userEvent.click(await screen.findByRole('button', { name: 'Views' }));
  await userEvent.click(await screen.findByRole('menuitem', { name: 'Save this view…' }));
  routes['GET /api/views'] = routes['POST /api/views'];
  await userEvent.type(await screen.findByLabelText(/Name/), 'Failing CI');
  await userEvent.click(screen.getByRole('button', { name: 'Save' }));
  const post = requests.find((r) => r.method === 'POST')!;
  expect(await post.json()).toEqual({ name: 'Failing CI', page: '/repositories', query: 'ci=Failing' });
  await userEvent.click(screen.getByRole('button', { name: 'Views' }));
  expect((await screen.findByRole('menuitem', { name: 'Failing CI' })).getAttribute('href')).toBe('/repositories?ci=Failing');
});

test('a work item shows its periods per board and what is estimated', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/work-items/7'] = { body: {
    item: { workItemId: 7, title: 'Fix sign-in', url: 'https://github.test/i/7', repository: 'acme/api', status: 'In progress', category: 'Wip', workType: 'Bug', completedAt: null, cycleDays: null, leadDays: null,
      ageDays: 12, ageIsMinimum: true, isBlocked: false, blockedDays: 0, quality: 'Estimated', completedInBulk: false, unmappedStatuses: [], leftOut: 'UnknownCompletion' },
    state: 'Open', createdAt: '2026-11-01T09:00:00Z', closedAt: null, labels: ['bug'],
    cards: [{ projectId: 2, projectTitle: 'Roadmap', isOpen: true, periods: [
      { status: 'In progress', category: 'Wip', activity: 'Active', startedAt: '2026-12-01T09:00:00Z', endedAt: null, startIsKnown: false, quality: 'Estimated' }] }],
  } };
  open('/items/7');
  expect(await screen.findByRole('heading', { name: 'Fix sign-in' })).toBeTruthy();
  expect(screen.getByText('First seen then; may have started earlier')).toBeTruthy();
  expect(screen.getByText(/at least 12 days/)).toBeTruthy();
  expect(screen.getByRole('link', { name: 'Open the project' }).getAttribute('href')).toBe('/projects/2');
});

test('CSV cells cannot run as formulas and keep commas, quotes and line breaks', async () => {
  const { csvCell, toCsv } = await import('./csv');
  expect(['=SUM(A1)', '+1', '-cmd', '@x', '\tx'].map(csvCell)).toEqual(["'=SUM(A1)", "'+1", "'-cmd", "'@x", "'\tx"]);
  expect(csvCell(-3)).toBe('-3');
  expect(csvCell('a, "b"\nc')).toBe('"a, ""b""\nc"');
  expect(csvCell(null)).toBe('');
  expect(toCsv([{ n: 'Café' }], [['Name', (r: { n: string }) => r.n]])).toBe('\uFEFFName\r\nCafé\r\n');
});

test('an export holds the rows the filters show, and nothing else', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/repositories'] = { body: [repository, { ...repository, id: 3, name: 'web', ci: 'Passing' }] };
  routes['GET /api/repository-health'] = { body: [] };
  let blob: Blob | undefined;
  URL.createObjectURL = (b: Blob) => { blob = b; return 'blob:x'; };
  URL.revokeObjectURL = () => {};
  const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
  open('/repositories?ci=Failing');
  await userEvent.click(await screen.findByRole('button', { name: 'Export CSV' }));
  expect(click).toHaveBeenCalled();
  const lines = (await blob!.text()).replace('\uFEFF', '').trim().split('\r\n');
  expect(lines).toHaveLength(2);
  expect(lines[0]).toMatch(/^Organisation,Repository,Role/);
  expect(lines[1]).toMatch(/^acme,api,Code,no,no,,,Failing,/);
  click.mockRestore();
});

test('the work in progress of a project shows the oldest items of all, and sorts and filters all of them', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/projects'] = { body: [{ id: 4, organisation: 'acme', number: 1, title: 'Roadmap', description: null, url: 'https://github.test/p', isPrivate: false, isClosed: false, updatedAt: '2026-12-01T09:00:00Z',
    items: 40, archivedItems: 0, withoutStatus: 0, unreadable: 0, statuses: [], repositories: 0, missingSince: null }] };
  routes['GET /api/relationships'] = { body: [] };
  routes['GET /api/flow/items'] = { body: Array.from({ length: 40 }, (_, i) => ({ workItemId: i, title: `Item ${i}`, url: null, repository: 'acme/api', status: i === 0 ? 'Review' : 'Doing', category: 'Wip', workType: 'Bug',
    completedAt: null, cycleDays: null, leadDays: null, ageDays: i, ageIsMinimum: false, isBlocked: false, blockedDays: 0, quality: 'GitHubHistory', completedInBulk: false, unmappedStatuses: [], leftOut: null, labels: [], projects: ['Roadmap'] })) };
  open('/projects/4');
  const section = within(await screen.findByRole('region', { name: 'In progress' }));
  const titles = () => section.getAllByRole('link', { name: /^Item/ }).map((l) => l.textContent);
  expect(await section.findByText('40 of 40 items')).toBeTruthy();
  expect(titles()).toHaveLength(15);
  expect(titles()[0]).toBe('Item 39');
  await userEvent.click(section.getByRole('button', { name: 'Age' }));
  expect(titles()[0]).toBe('Item 0');
  expect(section.getByRole('link', { name: /full list/ }).getAttribute('href')).toBe('/flow/items?metric=InProgress&project=4&sort=-age');
});

test('the sprint report opens on the running sprint, lists the items behind a figure and says what counts as delivered', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [{ id: 1, login: 'acme', name: null, countsInTotals: true, lastSuccessfulSync: '2026-12-20T09:00:00Z' }] };
  const project = (id: number, title: string, hasIterations: boolean) => ({ id, organisation: 'acme', number: id, title, description: null, url: 'https://github.test/p', isPrivate: false, isClosed: false, items: 2, statuses: [], repositories: 0, missingSince: null, hasIterations });
  routes['GET /api/projects'] = { body: [project(1, 'A board without', false), project(2, 'Roadmap', true)] };
  const none = { count: 0, median: null, average: null, p85: null, p95: null };
  const sprint = (id: number, firstDay: string, lastDay: string, isRunning: boolean, lists: object) => ({
    period: { iterationId: id, title: `Sprint ${id}`, firstDay, lastDay, from: `${firstDay}T00:00:00Z`, to: `${lastDay}T23:59:59Z` }, isRunning, started: [], inProgress: [], carriedOver: [], delivered: [], done: [], returned: [], planned: [], plannedDelivered: [], unplanned: [],
    development: none, release: none, withinTarget: null, skippedDevelopment: [], skippedDelivery: [], inBulk: [], scope: 'NotRecorded', scopeAtStart: [], scopeAdded: [], scopeRemoved: [], undated: [], ...lists });
  const item = (workItemId: number, title: string, stage: string, rest: object) => ({ workItemId, title, url: null, repository: 'acme/api', workType: 'Bug', status: stage === 'Delivered' ? 'Delivered' : 'In progress', stage, startedAt: '2026-12-02T09:00:00Z', deliveredAt: null, doneAt: null,
    developmentDays: null, releaseDays: null, ageDays: 12, ageIsMinimum: false, sprints: 2, skippedDevelopment: false, skippedDelivery: false, labels: [], movedDays: 4, movedIsMinimum: false, lastActivityAt: null, attention: [], columnDays: [null, null, null, null], deliveredBy: null, ...rest });
  routes['GET /api/sprints'] = { body: { projectId: 2, title: 'Roadmap', hasIterations: true, leftOut: 3,
    statuses: [{ name: 'In progress', stage: 'Development' }, { name: 'Delivered', stage: 'Delivered' }, { name: 'In review', stage: 'Delivered' }, { name: 'Done', stage: 'Done' }],
    stalledDays: 7,
    columns: [{ name: 'In progress', stage: 'Development', now: 1, recent: { ...none, count: 30, median: 2.5, p85: 8 }, sprints: [{ ...none, count: 6, median: 4.4 }, none] }, { name: 'Delivered', stage: 'Delivered', now: 1, recent: { ...none, count: 3 }, sprints: [none, none] }],
    items: [item(7, 'Slow work', 'Development', { attention: ['PastTarget', 'Stalled'], movedDays: 11, lastActivityAt: '2026-12-19T09:00:00Z' }), item(9, 'Waiting for an answer', 'Development', { attention: ['Blocked'], ageDays: 30 }),
      item(8, 'Shipped work', 'Delivered', { deliveredAt: '2026-12-05T09:00:00Z', deliveredBy: '2026-12-05T09:00:00Z', developmentDays: 3, columnDays: [2, null, null, null] })],
    report: { sprints: [sprint(1, '2026-11-30', '2026-12-13', false, { started: [7, 8], inProgress: [7], delivered: [8], planned: [7, 8], plannedDelivered: [8], scope: 'Recorded', scopeAtStart: [7], scopeAdded: [8, 9], scopeRemoved: [9] }), sprint(2, '2026-12-14', '2026-12-27', true, { inProgress: [7], carriedOver: [7], undated: [8] })],
      developmentTarget: { days: 9, median: 3.2, items: 40, months: 6 }, releaseTarget: { days: null, median: null, items: 4, months: 12 }, forecast: { days: 14, atLeast85: 5, atLeast50: 8, basedOnDays: 183 },
      flow: [{ week: '2026-12-14', development: 1, delivered: 1, done: 0 }, { week: '2026-12-21', development: 1, delivered: 1, done: 0 }] } } };
  open('/sprints');

  // The board with iterations comes first, and its running sprint is chosen.
  expect((await screen.findByLabelText<HTMLSelectElement>('Sprint')).selectedOptions[0]!.textContent).toBe('Sprint 2 (running)');
  expect(requests.some((r) => r.url.endsWith('/api/sprints?project=2'))).toBe(true);
  expect(screen.getByText(/Delivered: Delivered, In review\./)).toBeTruthy();
  expect(screen.getByText(/3 issues left out/)).toBeTruthy();
  expect(screen.getByText(/Not counted: 1 item found in another column/)).toBeTruthy();
  expect(screen.getByRole('link', { name: 'Show the items' }).getAttribute('href')).toContain('show=undated');
  expect(screen.getByText('0 items started this sprint, 1 carried over')).toBeTruthy();
  expect(screen.getByText('9 days')).toBeTruthy();
  expect(screen.getByText('5 items or more')).toBeTruthy();
  expect(screen.getByText('Needs 20 items with both moments known.')).toBeTruthy();
  expect(screen.getByRole('img', { name: /^Work item age: 1 item\. 85% within 9 days/ })).toBeTruthy();


  // The list for today: most reasons first. Its filters stay apart from those of the other table.
  const today = within(screen.getByRole('region', { name: 'Needs attention today' }));
  expect(today.getAllByRole('link').map((l) => l.textContent)).toEqual(['Slow work', 'Waiting for an answer']);
  expect(today.getByText('Past the SLE of 9 days')).toBeTruthy();
  await userEvent.click(today.getByRole('button', { name: 'Filter and sort: Why' }));
  await userEvent.click(await screen.findByRole('checkbox', { name: 'Blocked' }));
  await userEvent.keyboard('{Escape}');
  expect(today.getAllByRole('link').map((l) => l.textContent)).toEqual(['Waiting for an answer']);
  expect(within(screen.getByRole('region', { name: 'Still in progress: Sprint 2' })).getByRole('link', { name: 'Slow work' })).toBeTruthy();
  await userEvent.click(today.getByRole('button', { name: 'Clear all' }));
  expect(today.getAllByRole('link')).toHaveLength(2);

  const columns = within(screen.getByRole('region', { name: 'Time per column' }));
  expect(columns.getByRole('row', { name: /^In progress In development 1 2[.,]5 days 8 days 30 – 0$/ })).toBeTruthy();
  expect(columns.getByRole('row', { name: /^Delivered Delivered 1 too few too few 3 – 0$/ })).toBeTruthy();

  await userEvent.selectOptions(screen.getByLabelText('Sprint'), 'Sprint 1');
  expect(columns.getByRole('row', { name: /30 4[.,]4 days 6$/ })).toBeTruthy();
  expect(within(screen.getByRole('region', { name: 'Slowest deliveries: Sprint 1' })).getByRole('row', { name: /Shipped work.* 3 days 2 days 1 days?$/ })).toBeTruthy();
  // Scope: what came in and went out, only for sprints where it was recorded.
  const scope = within(screen.getByRole('region', { name: 'Scope change: Sprint 1' }));
  expect(scope.getAllByRole('row').slice(1).map((r) => r.textContent)).toEqual(['At the start10 (0%)', 'Added later21 (50%)', 'Removed10 (0%)', 'In the sprint at the end21 (50%)']);
  await userEvent.click(scope.getByRole('link', { name: 'Added later' }));
  expect(within(screen.getByRole('region', { name: 'Added during the sprint: Sprint 1' })).getAllByRole('link', { name: /work|answer/ }).map((l) => l.textContent).sort()).toEqual(['Shipped work', 'Waiting for an answer']);
  await userEvent.selectOptions(screen.getByLabelText('Sprint'), 'Sprint 2 (running)');
  expect(within(screen.getByRole('region', { name: 'Scope change: Sprint 2' })).getByText(/^Not recorded\./)).toBeTruthy();
  expect(screen.getByRole('heading', { name: 'Still in progress: Sprint 2' })).toBeTruthy();
  expect(within(screen.getByLabelText('Items to list')).queryByRole('option', { name: /Added during/ })).toBeNull();
  await userEvent.selectOptions(screen.getByLabelText('Sprint'), 'Sprint 1');

  await userEvent.click(screen.getByRole('link', { name: /^Delivered 1/ }));
  expect(screen.getByRole('heading', { name: 'Delivered: Sprint 1' })).toBeTruthy();
  const list = within(screen.getByRole('region', { name: 'Delivered: Sprint 1' }));
  expect(list.getByRole('link', { name: 'Shipped work' }).getAttribute('href')).toBe('/items/8');
  expect(list.queryByRole('link', { name: 'Slow work' })).toBeNull();
  expect(screen.getByRole('link', { name: /^Planned and delivered 1 of 2/ })).toBeTruthy();
  expect(screen.queryByText('No sprint is running')).toBeNull();
});

const changesView = (monday: string, extra: object = {}) => ({
  monday, sunday: monday.slice(0, 8) + String(Number(monday.slice(8)) + 6).padStart(2, '0'), isRunning: false, quiet: ['Quiet board'], undated: 3,
  totals: ['Added', 'Started', 'Delivered', 'Done', 'MovedBack', 'BackAndForth', 'PastTarget'].map((kind) => ({ kind, cards: kind === 'Delivered' ? 2 : 0, inBulk: kind === 'Done' ? 12 : 0, before: kind === 'Delivered' ? 5 : 0 })),
  boards: [{ projectId: 4, title: 'Roadmap', organisation: 'acme', targetDays: 9, cards: [
    changedCard(1, 'Login page', 'In progress', 'Delivered', [{ kind: 'Started', at: `${monday}T09:00:00Z`, inBulk: false }, { kind: 'Delivered', at: `${monday}T12:00:00Z`, inBulk: false }]),
    changedCard(2, 'Search', 'In progress', 'Delivered', [{ kind: 'Delivered', at: `${monday}T12:00:00Z`, inBulk: false }]),
    ...Array.from({ length: 12 }, (_, n) => changedCard(10 + n, `Old work ${n}`, 'Delivered', 'Done', [{ kind: 'Done', at: `${monday}T13:00:00Z`, inBulk: true }])),
  ] }], ...extra });
const changedCard = (workItemId: number, title: string, statusBefore: string | null, statusAfter: string, changes: object[]) => ({ workItemId, title, url: null, repository: 'acme/api', workType: 'Bug', labels: [], statusBefore, statusAfter, changes });

test('a week shows its cards per project, folds a bulk change and opens other weeks', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/projects'] = { body: [] };
  routes['GET /api/changes'] = { body: changesView('2026-12-14') };
  open('/changes?project=4');
  const board = within(await screen.findByRole('region', { name: 'Roadmap' }));
  expect(board.getByRole('row', { name: /Login page acme\/api Started, Delivered In progress → Delivered/ })).toBeTruthy();
  expect(screen.getByRole('link', { name: 'Delivered 2 5 the week before' }).getAttribute('href')).toBe('/changes?week=2026-12-14&project=4&show=Delivered');
  expect(screen.getByRole('link', { name: /^Done 0/ }).textContent).toContain('and 12 in bulk');
  expect(screen.getByText('No changes: Quiet board.')).toBeTruthy();
  expect(screen.getByText(/^Not counted: 3 cards found in another column/)).toBeTruthy();

  // The bulk change is one line until it is opened.
  expect(board.queryByText('Old work 0')).toBeNull();
  expect(board.getByText(/^12 cards moved in bulk, now in Done on /)).toBeTruthy();
  await userEvent.click(board.getByRole('button', { name: 'Show cards' }));
  expect(board.getByText('Old work 0')).toBeTruthy();

  await userEvent.click(screen.getByRole('link', { name: /^Started 0/ }));
  expect(screen.getByText(/^Only: Started\. 1 card on 1 project\./)).toBeTruthy();
  expect(screen.queryByText('Search')).toBeNull();
  await userEvent.click(screen.getByRole('link', { name: 'Show all changes' }));
  expect(screen.getByText('Search')).toBeTruthy();

  routes['GET /api/changes'] = { body: changesView('2026-12-21', { isRunning: true, boards: [] }) };
  await userEvent.click(screen.getByRole('button', { name: 'Week after' }));
  expect(await screen.findByText('No card changed stage in this week.')).toBeTruthy();
  expect(requests.at(-1)!.url).toContain('/api/changes?week=2026-12-21&project=4');
  expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Week after' }).disabled).toBe(true);
});

test('data quality counts problems per project and lists the cards behind a number', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [organisation] };
  const card = (workItemId: number, projectId: number, title: string, problems: string[], rest: object = {}) => ({ workItemId, projectId, project: projectId === 4 ? 'Roadmap' : 'Platform', organisation: 'acme', title, url: 'https://github.test/i', repository: 'acme/api', status: 'Delivered',
    isClosed: true, days: 120.6, daysAreMinimum: false, problems, unknownStatuses: [], labels: [], ...rest });
  routes['GET /api/data-quality'] = { body: { longDays: 90,
    boards: [{ projectId: 4, title: 'Roadmap', organisation: 'acme', url: 'https://github.test/4', cards: 30, sprintsEndedOn: '2026-11-21' }, { projectId: 5, title: 'Platform', organisation: 'acme', url: 'https://github.test/5', cards: 10, sprintsEndedOn: null }, { projectId: 6, title: 'Tidy', organisation: 'acme', url: 'https://github.test/6', cards: 3, sprintsEndedOn: null }],
    cards: [card(1, 4, 'Forgotten release', ['LongDelivered']), card(2, 4, 'Never closed', ['OpenInDone'], { status: 'Done', isClosed: false, daysAreMinimum: true }), card(3, 5, 'Odd one', ['UnknownStatus'], { status: 'Parked', unknownStatuses: ['Parked'], days: null })] } };
  open('/data-quality');
  expect((await screen.findByRole('alert')).textContent).toMatch(/Roadmap: the last iteration ended on .*2026/);
  expect(screen.getByText('No problems found: Tidy.')).toBeTruthy();
  const cards = within(screen.getByRole('region', { name: 'Cards to look at' }));
  expect(cards.getByText('Status without a meaning: Parked')).toBeTruthy();
  expect(cards.getByText('at least 120 days')).toBeTruthy();
  await userEvent.click(screen.getByRole('link', { name: 'Delivered for over 90 days, Roadmap: 1' }));
  expect(cards.getByRole('status').textContent).toBe('1 of 3 cards');
  expect(cards.getByRole('link', { name: 'Open Forgotten release on GitHub' }).getAttribute('href')).toBe('https://github.test/i');
  expect(cards.queryByText('Odd one')).toBeNull();
});

function relationships() {
  routes['GET /api/organisations'] = { body: [organisation] };
  const board = (id: number, title: string, isClosed = false) => ({ id, organisation: 'acme', number: id, title, description: null, url: `https://github.test/p${id}`, isPrivate: false, isClosed, items: 2, statuses: [], repositories: 1, missingSince: null, hasIterations: false });
  const relation = (projectId: number, projectTitle: string, repositoryId: number, repositoryName: string, rest: object) => ({ projectId, projectTitle, repositoryId, repositoryName, state: 'Confirmed', decision: 'None', isLinked: false, itemCount: 0, inferredReferences: 0, hasConflict: false, ...rest });
  routes['GET /api/projects'] = { body: [board(1, 'Roadmap'), board(2, 'Platform'), board(3, 'Old board', true), board(4, 'Empty board')] };
  routes['GET /api/repositories'] = { body: [{ ...repository, id: 1, name: 'api' }, { ...repository, id: 2, name: 'docs' }, { ...repository, id: 5, name: 'lonely' }] };
  routes['GET /api/relationships'] = { body: [relation(1, 'Roadmap', 1, 'acme/api', { isLinked: true, itemCount: 12 }), relation(2, 'Platform', 1, 'acme/api', { itemCount: 1 }), relation(1, 'Roadmap', 2, 'acme/docs', { state: 'Inferred', inferredReferences: 3 }),
    relation(3, 'Old board', 2, 'acme/docs', { itemCount: 4 }), relation(2, 'Platform', 2, 'acme/docs', { state: 'Rejected', decision: 'Rejected', itemCount: 2, hasConflict: true })] };
  routes['GET /api/relationships/shared-cards'] = { body: [{ projectId: 1, otherProjectId: 2, cards: 6 }] };
  routes['GET /api/views'] = { body: [] };
}

test('the relationship map narrows to what is connected, explains it and records a decision', async () => {
  session('Editor');
  relationships();
  routes['PUT /api/relationships/1/2'] = { body: null };
  open('/relationships');
  const map = within(await screen.findByRole('region', { name: 'Map' })), panel = within(screen.getByRole('region', { name: 'Details' }));
  // The closed board is left out until it is asked for, the rejected relationship is named.
  expect(await map.findByRole('link', { name: 'Roadmap, 2 relationships' })).toBeTruthy();
  expect(map.queryByRole('link', { name: /Old board/ })).toBeNull();
  expect(map.getByText('Not on the map: 1 board and 1 repository without any known relationship.')).toBeTruthy();
  expect(panel.getByRole('link', { name: '1 rejected relationship' }).getAttribute('href')).toBe('/relationships?view=table&state=Rejected');
  await userEvent.click(screen.getByLabelText('Closed boards'));
  expect(map.getByRole('link', { name: 'Old board, closed, 1 relationship' })).toBeTruthy();
  await userEvent.click(screen.getByLabelText('Closed boards'));

  await userEvent.click(map.getByRole('link', { name: /^Roadmap/ }));
  expect(panel.getByRole('heading', { name: 'Roadmap' })).toBeTruthy();
  expect(panel.getByText('linked on GitHub, 12 cards')).toBeTruthy();
  expect(await panel.findByText('6 cards on both')).toBeTruthy();
  expect(map.getByRole('link', { name: /^Roadmap/ }).getAttribute('aria-current')).toBe('true');
  await userEvent.click(panel.getByRole('button', { name: 'Confirm Roadmap and acme/docs' }));
  expect(await requests.find((r) => r.method === 'PUT')!.json()).toEqual({ decision: 'Confirmed' });

  await userEvent.click(panel.getByRole('link', { name: 'docs' }));
  expect(panel.getByRole('heading', { name: 'docs' })).toBeTruthy();
  expect(panel.getByText('Rejected here, but GitHub still shows it')).toBeTruthy();
  await userEvent.keyboard('{Escape}');
  expect(panel.getByRole('heading', { name: 'Where to start' })).toBeTruthy();

  await userEvent.type(screen.getByLabelText('Find a board or repository'), 'platf');
  expect(map.getAllByRole('link').map((l) => l.getAttribute('title'))).toEqual(['Platform', 'api']);
  await userEvent.click(screen.getByRole('radio', { name: 'Table' }));
  expect(await screen.findByRole('row', { name: /Platform acme\/api Confirmed/ })).toBeTruthy();
});

test('one line opens by its address, a pair without a relationship can be added, and viewers decide nothing', async () => {
  session('Editor');
  relationships();
  routes['PUT /api/relationships/4/5'] = { body: null };
  open('/relationships?project=4&repository=5');
  await userEvent.click(await screen.findByRole('button', { name: 'Add this relationship' }));
  expect(await requests.find((r) => r.method === 'PUT')!.json()).toEqual({ decision: 'Added' });
});

test('viewers see the evidence of a line without buttons, and an old view with column filters opens the table', async () => {
  session('Viewer');
  relationships();
  const { unmount } = open('/relationships?project=1&repository=2');
  expect(await screen.findByText('Why: 3 references.')).toBeTruthy();
  expect(screen.queryByRole('button', { name: /Confirm|Reject|Undo/ })).toBeNull();
  unmount();
  open('/relationships?state=Rejected&sort=repositoryName');
  expect(await screen.findByRole('row', { name: /Platform acme\/docs Rejected/ })).toBeTruthy();
  expect(screen.queryByRole('region', { name: 'Map' })).toBeNull();
});

test('the ticket tree opens from the overview, groups per repository and explains a ticket', async () => {
  session('Viewer');
  const ticket = (id: number, title: string, rest: object) => ({ id, title, url: `https://github.test/${id}`, repository: 'acme/api', number: id, isPrivate: false, state: 'Open', issueType: null, projectId: 1, project: 'Roadmap', status: 'To do', stage: 'ToDo', parentId: null, blockedBy: [], ...rest });
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/views'] = { body: [] };
  routes['GET /api/tickets'] = { body: [
    ticket(1, 'Safer sign-in', { issueType: 'Epic', stage: 'Development', status: 'In progress' }), ticket(2, 'Old epic', { issueType: 'Epic', state: 'Closed', stage: 'Done', status: 'Done' }), ticket(3, 'Child of old', { parentId: 2 }),
    ticket(4, 'Add a key', { parentId: 1, stage: 'Done', status: 'Done' }), ticket(7, 'Test the key', { parentId: 1, stage: 'Done', status: 'Done' }), ticket(5, 'Show the key', { parentId: 1, repository: 'acme/web', blockedBy: [6] }), ticket(6, 'Choose a library', { projectId: null, project: null, status: null, stage: 'NoBoard' }),
  ] };
  open('/tickets');
  const epics = within(await screen.findByRole('region', { name: 'Epics' }));
  expect(epics.getAllByRole('link')).toHaveLength(1);
  // The search also finds a ticket inside a tree.
  await userEvent.type(screen.getByLabelText('Find a ticket'), 'old');
  expect(screen.getByText('Nothing found')).toBeTruthy();
  await userEvent.click(screen.getByLabelText('Closed ones too (1)'));
  expect(screen.getByRole('link', { name: /Old epic/ })).toBeTruthy();
  await userEvent.clear(screen.getByLabelText('Find a ticket'));

  await userEvent.click(screen.getByRole('link', { name: /Safer sign-in.*2 of 3 done/ }));
  const tree = within(screen.getByRole('region', { name: 'Tree' })), details = within(screen.getByRole('region', { name: 'Details' }));
  // The group names the repository, so its cards have only the number.
  expect(within(tree.getByRole('group', { name: 'acme/api' })).getAllByRole('link').map((l) => l.textContent)).toEqual([expect.stringMatching(/Add a key#4/), expect.stringMatching(/Test the key#7/)]);
  await userEvent.click(within(tree.getByRole('group', { name: 'acme/web' })).getByRole('link', { name: /Show the key.*waits for api#6/ }));
  expect(details.getByRole('heading', { name: 'Show the key' })).toBeTruthy();
  expect(details.getByRole('link', { name: 'History' }).getAttribute('href')).toBe('/items/5');
  await userEvent.click(details.getByRole('link', { name: 'Choose a library' }));
  // It is on no board, so it has no history here.
  expect(within(screen.getByRole('region', { name: 'Details' })).queryByRole('link', { name: 'History' })).toBeNull();
  expect(screen.getByText('No tickets below this one.')).toBeTruthy();
  expect(within(screen.getByRole('region', { name: 'Details' })).getByText('Other tickets wait for this one')).toBeTruthy();
});

test('a ticket without links says so', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/views'] = { body: [] };
  routes['GET /api/tickets'] = { body: [] };
  open('/tickets?ticket=99');
  expect(await screen.findByText('No linked tickets yet')).toBeTruthy();
});

test('missing links show checklists first, and similar epics and epics without the type apart', async () => {
  session('Viewer');
  const ticket = (id: number, title: string, rest: object = {}) => ({ id, title, url: `https://github.com/acme/api/issues/${id}`, repository: 'acme/api', number: id, isPrivate: false, state: 'Open', issueType: null, projectId: 1, project: 'Roadmap', status: 'To do', stage: 'ToDo', parentId: null, blockedBy: [], ...rest });
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/views'] = { body: [] };
  routes['GET /api/tickets/missing-links'] = { body: {
    tickets: [ticket(1, 'Plan the move'), ticket(2, 'Move the data', { state: 'Closed' }), ticket(3, 'Write the guide', { repository: 'acme/docs' }), ticket(4, 'Servers part one'), ticket(5, 'Servers part two')],
    links: [{ kind: 'Mention', from: 1, to: 4, isDismissed: false }, { kind: 'Mention', from: 5, to: 3, isDismissed: false }, { kind: 'Checklist', from: 1, to: 2, isDismissed: false }], similarEpics: [[4, 5]], untyped: [1],
  } };
  open('/missing-links');
  const pairs = within(await screen.findByRole('region', { name: 'Tickets that name each other' }));
  const rows = () => pairs.getAllByRole('row').slice(1).map((r) => r.textContent);
  // Then mentions, those between two repositories first.
  expect(rows()).toEqual([expect.stringMatching(/Plan the move.*In its checklistMove the data.*closed/), expect.stringMatching(/Servers part two.*Write the guide.*Different/), expect.stringMatching(/Plan the move.*Mentions it.*Servers part one.*Same/)]);
  expect(pairs.getByRole('link', { name: 'Move the data' }).getAttribute('href')).toBe('https://github.com/acme/api/issues/2');
  expect(within(screen.getByRole('region', { name: 'Epics that may belong together (1)' })).getAllByRole('link')).toHaveLength(2);
  expect(within(screen.getByRole('region', { name: 'Work as an epic, without the type (1)' })).getByRole('link', { name: 'Plan the move' })).toBeTruthy();
  // Viewers cannot dismiss, and there is nothing dismissed to show.
  expect(pairs.queryByRole('button', { name: /Not a link/ })).toBeNull();
  expect(pairs.queryByRole('checkbox')).toBeNull();
  await userEvent.type(screen.getByRole('searchbox'), 'docs#3');
  expect(rows()).toEqual([expect.stringMatching(/Write the guide/)]);
});

test('without suggestions the page for missing links says so', async () => {
  session('Viewer');
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/views'] = { body: [] };
  routes['GET /api/tickets/missing-links'] = { body: { tickets: [], links: [], similarEpics: [], untyped: [] } };
  open('/missing-links');
  expect(await screen.findByText('Nothing to suggest')).toBeTruthy();
});

test('an editor dismisses a suggestion, finds it back and undoes it', async () => {
  session('Editor');
  const ticket = (id: number, title: string) => ({ id, title, url: null, repository: 'acme/api', number: id, isPrivate: false, state: 'Open', issueType: null, projectId: 1, project: 'Roadmap', status: 'To do', stage: 'ToDo', parentId: null, blockedBy: [] });
  const answer = (isDismissed: boolean) => ({ body: { tickets: [ticket(1, 'Plan'), ticket(2, 'Build'), ticket(3, 'Test')], links: [{ kind: 'Mention', from: 2, to: 1, isDismissed }, { kind: 'Mention', from: 3, to: 1, isDismissed: false }], similarEpics: [], untyped: [] } });
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/views'] = { body: [] };
  routes['GET /api/tickets/missing-links'] = answer(false);
  routes['PUT /api/tickets/missing-links/2/1'] = { body: null };
  open('/missing-links');
  const button = await screen.findByRole('button', { name: 'Not a link: Build and Plan' });
  routes['GET /api/tickets/missing-links'] = answer(true);
  await userEvent.click(button);
  const checkbox = await screen.findByLabelText('Dismissed too (1)');
  expect(screen.queryByRole('row', { name: /Build/ })).toBeNull();
  expect(screen.getByRole('row', { name: /Test/ })).toBeTruthy();
  await userEvent.click(checkbox);
  routes['GET /api/tickets/missing-links'] = answer(false);
  await userEvent.click(screen.getByRole('button', { name: 'Undo for Build and Plan' }));
  expect(await screen.findByRole('button', { name: 'Not a link: Build and Plan' })).toBeTruthy();
  expect(await Promise.all(requests.filter((r) => r.method === 'PUT').map((r) => r.json()))).toEqual([{ isDismissed: true }, { isDismissed: false }]);
});

test('the timeline shows a tree with its dates, changes scale and takes tickets on and off', async () => {
  session('Viewer');
  const ticket = (id: number, title: string, rest: object = {}) => ({ id, title, url: null, repository: 'acme/api', number: id, isPrivate: false, state: 'Open', issueType: null, projectId: 1, project: 'Roadmap', status: 'To do', stage: 'ToDo', parentId: null, blockedBy: [], ...rest });
  const ago = (days: number) => new Date(Date.now() - days * 86_400_000).toISOString();
  const time = (id: number, rest: object = {}) => ({ id, startedAt: null, startIsKnown: false, endedAt: null, endIsKnown: false, end: null, dueOn: null, ...rest });
  routes['GET /api/organisations'] = { body: [organisation] };
  routes['GET /api/views'] = { body: [] };
  routes['GET /api/tickets/find'] = { body: [{ id: 9, title: 'Loose ticket', repository: 'acme/web', number: 9, state: 'Open' }] };
  const answer = (...more: object[]) => ({ body: {
    tickets: [ticket(1, 'Safer sign-in'), ticket(2, 'Add a key', { parentId: 1, status: 'Done', stage: 'Done' }), ticket(3, 'Show the key', { parentId: 1, blockedBy: [2] }), ticket(4, 'Other plan'), ticket(5, 'Its child', { parentId: 4 }), ...more],
    times: [time(1), time(2, { startedAt: ago(20), startIsKnown: true, endedAt: ago(10), endIsKnown: true, end: 'Done' }), time(3, { dueOn: '2027-02-01' }), time(4), time(5), time(9)],
  } });
  routes['GET /api/tickets/timeline'] = answer();
  open('/timeline');
  const chart = within(await screen.findByRole('region', { name: 'Timeline' }));
  const names = () => chart.queryAllByRole('listitem').map((r) => within(r).getByRole('link').textContent);
  expect(names()).toEqual(['Safer sign-in', 'Other plan']);
  await userEvent.selectOptions(screen.getByLabelText('Tickets'), 'Safer sign-in');
  expect(names()).toEqual(['Safer sign-in', 'Add a key', 'Show the key']);
  expect(chart.getAllByRole('listitem')[1]!.textContent).toMatch(/Started .*, done /);
  expect(chart.getAllByRole('listitem')[2]!.textContent).toMatch(/Not started.*Milestone due/);
  await userEvent.click(screen.getByLabelText('Hide tickets without dates'));
  expect(names()).toEqual(['Safer sign-in', 'Add a key']);
  await userEvent.click(chart.getByRole('link', { name: 'Add a key' }));
  expect(within(screen.getByRole('region', { name: 'Details' })).getByText(/^Started .*, done /)).toBeTruthy();
  await userEvent.click(screen.getByLabelText('Hide tickets without dates'));

  await userEvent.click(screen.getByRole('button', { name: 'Remove Show the key' }));
  expect(names()).toEqual(['Safer sign-in', 'Add a key']);
  await userEvent.click(screen.getByRole('button', { name: 'Put back 1 ticket' }));
  expect(names()).toHaveLength(3);
  await userEvent.click(screen.getByText('Weeks'));
  expect(chart.getAllByText(/^Week \d+$/)).toHaveLength(12);

  routes['GET /api/tickets/timeline'] = answer(ticket(9, 'Loose ticket'));
  await userEvent.type(screen.getByRole('combobox', { name: 'Add a ticket' }), 'loose');
  await userEvent.click(await screen.findByRole('option', { name: 'web#9 Loose ticket' }));
  expect(await chart.findByRole('link', { name: 'Loose ticket' })).toBeTruthy();
  expect(new URL(requests.filter((r) => r.url.includes('/timeline')).at(-1)!.url).searchParams.getAll('add')).toEqual(['1', '9']);
  await userEvent.click(screen.getByRole('button', { name: 'Remove Loose ticket' }));
  await waitFor(() => expect(names()).toHaveLength(3));
});

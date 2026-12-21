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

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
  routes = { 'GET /api/organisations': { body: [] }, 'GET /api/admin/organisations': { body: [] } };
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

test('a server error shows its reference and can be retried', async () => {
  session('Administrator');
  routes['GET /api/admin/users'] = { status: 500, body: { title: 'Something went wrong.', reference: 'abc-123' } };
  open('/admin/users');
  expect(await screen.findByText('Reference: abc-123')).toBeTruthy();
  routes['GET /api/admin/users'] = { body: [{ id: 2, login: 'robin', role: 'Viewer', isActive: true, lastSignInAt: null, access: [] }] };
  await userEvent.click(screen.getByRole('button', { name: 'Try again' }));
  expect(await screen.findByText('robin')).toBeTruthy();
});

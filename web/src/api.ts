import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import createClient from 'openapi-fetch';
import type { components, paths } from './api-types';

type Schemas = components['schemas'];
export type Session = Schemas['SessionView'];
export type User = Schemas['UserView'];
export type Role = Schemas['Role'];
export type Organisation = Schemas['OrganisationView'];
export type Setting = Schemas['SettingView'];

export const client = createClient<paths>({ baseUrl: window.location.origin, fetch: (request) => fetch(request) });

let csrfToken = '';
client.use({ onRequest: ({ request }) => { if (request.method !== 'GET') request.headers.set('X-CSRF-TOKEN', csrfToken); } });

export class ApiError extends Error {
  readonly status: number;
  readonly reference?: string;
  constructor(message: string, status: number, reference?: string) { super(message); this.status = status; this.reference = reference; }
}

/** Returns the data, or throws an error with the message the server meant for the user. */
export async function unwrap<T>(call: Promise<{ data?: T; error?: unknown; response: Response }>): Promise<T> {
  const { data, error, response } = await call;
  if (response.ok) return data as T;
  const problem = (error ?? {}) as { title?: string; reference?: string };
  throw new ApiError(problem.title ?? 'The server did not respond as expected.', response.status, response.status >= 500 ? problem.reference : undefined);
}

export function useSession() {
  return useQuery({
    queryKey: ['session'],
    queryFn: async () => {
      const session = await unwrap(client.GET('/api/session'));
      csrfToken = session.csrfToken;
      return session;
    },
  });
}

/** Saves a change and then refreshes everything it can influence. */
export function useChange<V, T>(change: (variables: V) => Promise<T>, ...refresh: string[]) {
  const queries = useQueryClient();
  return useMutation({
    mutationFn: change,
    onSuccess: () => Promise.all([...refresh, 'audit'].map((key) => queries.invalidateQueries({ queryKey: [key] }))),
  });
}

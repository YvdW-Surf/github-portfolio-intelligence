import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import createClient from 'openapi-fetch';
import type { components, paths } from './api-types';

type Schemas = components['schemas'];
export type Session = Schemas['SessionView'];
export type User = Schemas['UserView'];
export type Role = Schemas['Role'];
export type Organisation = Schemas['OrganisationView'];
export type ProjectChoice = Schemas['ProjectChoice'];
export type Setting = Schemas['SettingView'];
export type Repository = Schemas['RepositoryView'];
export type Project = Schemas['ProjectView'];
export type FlowItem = Schemas['FlowItemView'];
export type SprintReport = Schemas['SprintReportView'];
export type SprintFigures = Schemas['SprintFigures'];
export type SprintItem = Schemas['SprintItemView'];
export type AttentionReason = Schemas['AttentionReason'];
export type WeekChanges = Schemas['ChangesView'];
export type ChangeKind = Schemas['ChangeKind'];
export type ChangedBoard = Schemas['ChangedBoard'];
export type ChangedCard = Schemas['ChangedCard'];
export type QualityReport = Schemas['QualityView'];
export type QualityCard = Schemas['QualityCard'];
export type QualityProblem = Schemas['QualityProblem'];
export type StatusRow = Schemas['StatusRow'];
export type Relationship = Schemas['RelationshipView'];
export type Ticket = Schemas['TicketView'];
export type MissingLinks = Schemas['MissingLinksView'];
export type MissingLinkKind = Schemas['MissingLinkKind'];
export type TicketTime = Schemas['TicketTime'];
export type TicketEnd = NonNullable<Schemas['TicketEnd']>;
export type Timeline = Schemas['TimelineView'];
export type TicketStage = Schemas['TicketStage'];
export type CiState = Schemas['CiState'];
export type StatusCategory = NonNullable<Schemas['StatusCategory']>;
export type FlowActivity = NonNullable<Schemas['FlowActivity']>;
export type FlowMetric = Schemas['FlowMetric'];
export type LeftOut = NonNullable<Schemas['LeftOut']>;
export type Mapping = Schemas['Mapping'];
export type MetricQuality = Schemas['MetricQuality'];
export type WeekCount = Schemas['WeekCount'];
export type RepositoryHealth = Schemas['RepositoryHealthView'];
export type RepositoryRole = Schemas['RepositoryRole'];
export type HealthIndicator = Schemas['HealthIndicator'];
export type IndicatorResult = Schemas['IndicatorResult'];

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

/** Everything from GitHub is cached under 'data', so one refresh covers all pages. */
export const useProjects = () => useQuery({ queryKey: ['data', 'projects'], queryFn: () => unwrap(client.GET('/api/projects')) });
export const useRepositories = () => useQuery({ queryKey: ['data', 'repositories'], queryFn: () => unwrap(client.GET('/api/repositories')) });
export const useRelationships = () => useQuery({ queryKey: ['data', 'relationships'], queryFn: () => unwrap(client.GET('/api/relationships')) });
export const useDiscoveryReport = () => useQuery({ queryKey: ['data', 'report'], queryFn: () => unwrap(client.GET('/api/report')) });

/** Saves a change and then refreshes everything it can influence. */
export function useChange<V, T>(change: (variables: V) => Promise<T>, ...refresh: string[]) {
  const queries = useQueryClient();
  return useMutation({
    mutationFn: change,
    onSuccess: () => Promise.all([...refresh, 'audit'].map(async (key) => {
      // A first load that is still under way can hold the old situation, and refreshing alone would wait for that one.
      await queries.cancelQueries({ queryKey: [key] });
      await queries.invalidateQueries({ queryKey: [key] });
    })),
  });
}

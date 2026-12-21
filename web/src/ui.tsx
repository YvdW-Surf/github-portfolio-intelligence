import { Alert, Button, Center, Group, Loader, Stack, Text, Title } from '@mantine/core';
import { IconAlertTriangle, IconBan, IconCircleCheck, IconCircleX, IconMinus, IconPlayerPlay, IconQuestionMark, type Icon } from '@tabler/icons-react';
import type { UseQueryResult } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { ApiError, type CiState } from './api';

export const number = (value: number) => value.toLocaleString();
export const plural = (count: number, one: string, many = one + 's') => `${number(count)} ${count === 1 ? one : many}`;
export const formatDate = (value: string, withTime = false) =>
  new Date(value).toLocaleString(undefined, withTime ? { dateStyle: 'medium', timeStyle: 'short' } : { dateStyle: 'medium' });

export const ciLabels: Record<CiState, [label: string, icon: Icon, color: string]> = {
  Failing: ['Failing', IconCircleX, 'var(--state-critical)'],
  InProgress: ['Running', IconPlayerPlay, 'var(--flow-wip)'],
  Unknown: ['Unknown', IconQuestionMark, 'var(--flow-todo)'],
  Cancelled: ['Cancelled', IconBan, 'var(--state-warning)'],
  Passing: ['Passing', IconCircleCheck, 'var(--state-healthy)'],
  NoRuns: ['No runs', IconMinus, 'var(--flow-todo)'],
  NoWorkflow: ['No own workflow', IconMinus, 'var(--flow-todo)'],
};

export function CiLabel({ state }: { state: CiState }) {
  const [label, StateIcon, color] = ciLabels[state];
  return <Group gap={6} wrap="nowrap" c={color}><StateIcon size={16} aria-hidden /><Text size="sm" c={color}>{label}</Text></Group>;
}

/** A page with its title. Actions, such as the views menu, sit to the right of the title. */
export function Page({ title, description, actions, children }: { title: string; description?: string; actions?: ReactNode; children: ReactNode }) {
  return (
    <Stack gap="lg">
      <Group justify="space-between" align="flex-start" wrap="wrap">
        <div>
          <Title order={1} size="h2">{title}</Title>
          {description && <Text c="dimmed" maw={720}>{description}</Text>}
        </div>
        {actions && <Group gap="xs">{actions}</Group>}
      </Group>
      {children}
    </Stack>
  );
}

export function ErrorMessage({ error, retry }: { error: Error; retry?: () => void }) {
  const reference = error instanceof ApiError ? error.reference : undefined;
  return (
    <Alert color="red" variant="light" icon={<IconAlertTriangle aria-hidden />} title={error instanceof ApiError ? error.message : 'The server could not be reached.'}>
      {reference && <Text size="sm">Reference: {reference}</Text>}
      {retry && <Button mt="xs" size="xs" variant="default" onClick={retry}>Try again</Button>}
    </Alert>
  );
}

/** Shows loading and error states the same way everywhere. Earlier data stays visible when a refresh fails. */
export function Loaded<T>({ query, children }: { query: UseQueryResult<T>; children: (data: T) => ReactNode }) {
  const retry = () => void query.refetch();
  if (query.data === undefined)
    return query.error ? <ErrorMessage error={query.error} retry={retry} /> : <Center p="xl"><Loader aria-label="Loading" /></Center>;
  return <>{query.error && <ErrorMessage error={query.error} retry={retry} />}{children(query.data)}</>;
}

export function Empty({ icon: EmptyIcon, title, children }: { icon: Icon; title: string; children: ReactNode }) {
  return (
    <Group align="flex-start" wrap="nowrap" p="lg" className="empty">
      <EmptyIcon size={28} aria-hidden />
      <div><Text fw={600}>{title}</Text><Text c="dimmed" maw={600} component="div">{children}</Text></div>
    </Group>
  );
}

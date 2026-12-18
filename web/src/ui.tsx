import { Alert, Button, Center, Group, Loader, Stack, Text, Title } from '@mantine/core';
import { IconAlertTriangle, type Icon } from '@tabler/icons-react';
import type { UseQueryResult } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { ApiError } from './api';

export function Page({ title, description, children }: { title: string; description?: string; children: ReactNode }) {
  return (
    <Stack gap="lg">
      <div>
        <Title order={1} size="h2">{title}</Title>
        {description && <Text c="dimmed" maw={720}>{description}</Text>}
      </div>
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

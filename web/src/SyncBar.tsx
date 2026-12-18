import { Button, Group, Loader, Text } from '@mantine/core';
import { IconRefresh } from '@tabler/icons-react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef } from 'react';
import { Link } from 'react-router';
import { client, unwrap, useChange } from './api';
import { ErrorMessage, formatDate } from './ui';

/** Freshness of the data on every page. Old data stays visible while a synchronisation runs or after it failed. */
export function SyncBar({ canStart }: { canStart: boolean }) {
  const queries = useQueryClient();
  const query = useQuery({
    queryKey: ['sync'],
    queryFn: () => unwrap(client.GET('/api/sync')),
    refetchInterval: (q) => (isActive(q.state.data?.latest?.state) ? 3000 : 60_000),
  });
  const start = useChange(() => unwrap(client.POST('/api/sync')), 'sync');
  const latest = query.data?.latest;
  const active = isActive(latest?.state);
  const wasActive = useRef(false);
  useEffect(() => {
    if (wasActive.current && !active) for (const key of ['data', 'organisations', 'all-organisations']) void queries.invalidateQueries({ queryKey: [key] });
    wasActive.current = active;
  }, [active, queries]);
  if (!query.data) return null;

  const problems = <> <Link to="/report">See the report</Link></>;
  const text = !latest ? 'No data has been collected yet.'
    : latest.waitingUntil ? `Updating. Waiting for the hourly limit of GitHub until ${formatDate(latest.waitingUntil, true)}.`
    : active ? `Updating since ${formatDate(latest.createdAt, true)}: ${latest.organisations} organisations done, ${latest.requests} requests.`
    : latest.state === 'Succeeded' ? `Updated ${formatDate(latest.finishedAt!, true)}.`
    : latest.state === 'CompletedWithErrors' ? <>Updated {formatDate(latest.finishedAt!, true)}, but not everything could be read.{problems}</>
    : <>The update of {formatDate(latest.createdAt, true)} {latest.state === 'Failed' ? 'failed' : 'was interrupted'}. The data below is older.{problems}</>;
  return (
    <>
      <Group justify="space-between" mb="md">
        <Group gap="xs" role="status">{active && <Loader size="xs" aria-hidden />}<Text size="sm" c="dimmed" component="div">{text}</Text></Group>
        {canStart && <Button size="xs" variant="default" leftSection={<IconRefresh size={14} aria-hidden />} disabled={active} loading={start.isPending} onClick={() => start.mutate()}>Sync now</Button>}
      </Group>
      {start.error && <ErrorMessage error={start.error} />}
    </>
  );
}

const isActive = (state?: string) => state === 'Queued' || state === 'Running';

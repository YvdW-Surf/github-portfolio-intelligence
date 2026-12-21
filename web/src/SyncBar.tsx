import { Alert, Button, Group, Loader, Text } from '@mantine/core';
import { IconRefresh } from '@tabler/icons-react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useRef } from 'react';
import { Link } from 'react-router';
import { client, unwrap, useChange } from './api';
import { ErrorMessage, formatDate } from './ui';

/** After this, the data counts as old: a daily update was missed. */
const stale = 36 * 3600 * 1000;
const kinds = { Manual: 'Updating', Startup: 'Updating after a restart', Daily: 'Daily update' } as const;

/** Freshness of the data on every page. Old data stays visible while a synchronisation runs or after it failed. */
export function SyncBar({ canStart }: { canStart: boolean }) {
  const queries = useQueryClient();
  const query = useQuery({
    queryKey: ['sync'],
    queryFn: () => unwrap(client.GET('/api/sync')),
    refetchInterval: (q) => (isActive(q.state.data?.latest?.state) ? 3000 : 60_000),
  });
  const start = useChange((full: boolean) => unwrap(client.POST('/api/sync', { params: { query: { full } } })), 'sync');
  const latest = query.data?.latest;
  const active = isActive(latest?.state);
  const wasActive = useRef(false);
  useEffect(() => {
    if (wasActive.current && !active) for (const key of ['data', 'organisations', 'all-organisations']) void queries.invalidateQueries({ queryKey: [key] });
    wasActive.current = active;
  }, [active, queries]);
  if (!query.data) return null;

  const problems = <> <Link to="/report">See the report</Link></>;
  const what = latest ? `${kinds[latest.kind]}${latest.isFull ? ', reading everything' : ''}` : '';
  const text = !latest ? 'No data has been collected yet.'
    : latest.waitingUntil ? `${what}. Waiting for the hourly limit of GitHub until ${formatDate(latest.waitingUntil, true)}.`
    : active ? `${what} since ${formatDate(latest.createdAt, true)}: ${latest.organisations} organisations done, ${latest.requests} requests.`
    : latest.state === 'Succeeded' ? `Updated ${formatDate(latest.finishedAt!, true)}.`
    : latest.state === 'CompletedWithErrors' ? <>Updated {formatDate(latest.finishedAt!, true)}, but not everything could be read.{problems}</>
    : <>The update of {formatDate(latest.createdAt, true)} {latest.state === 'Failed' ? 'failed' : 'was interrupted'}. The data below is older.{problems}</>;
  const { dataFrom, neverComplete } = query.data;
  // Checked when the data arrives, not on every render.
  const old = dataFrom !== null && query.dataUpdatedAt - new Date(dataFrom).getTime() > stale;
  // While the first run is busy, the progress above says enough.
  const unread = neverComplete > 0 && latest !== null && !active;
  return (
    <>
      <Group justify="space-between" mb="md">
        <Group gap="xs" role="status">{active && <Loader size="xs" aria-hidden />}<Text size="sm" c="dimmed" component="div">{text}</Text></Group>
        {canStart && (
          <Group gap="xs">
            <Button size="xs" variant="subtle" disabled={active} loading={start.isPending && start.variables} onClick={() => start.mutate(true)}
              title="Reads everything instead of only what changed, as the weekly check does. Takes longer.">Check everything</Button>
            <Button size="xs" variant="default" leftSection={<IconRefresh size={14} aria-hidden />} disabled={active} loading={start.isPending && !start.variables} onClick={() => start.mutate(false)}>Sync now</Button>
          </Group>
        )}
      </Group>
      {unread ? <Alert color="yellow" mb="md">{neverComplete === 1 ? 'One organisation has' : `${neverComplete} organisations have`} never been read completely, so some figures are incomplete.{problems}</Alert>
        : old && <Alert color="yellow" mb="md">Some figures are from {formatDate(dataFrom, true)}: an organisation has not been read completely since.{problems}</Alert>}
      {start.error && <ErrorMessage error={start.error} />}
    </>
  );
}

const isActive = (state?: string) => state === 'Queued' || state === 'Running';

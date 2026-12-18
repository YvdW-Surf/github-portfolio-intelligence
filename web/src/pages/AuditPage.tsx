import { Button, Center, Table } from '@mantine/core';
import { useInfiniteQuery } from '@tanstack/react-query';
import { client, unwrap } from '../api';
import { ErrorMessage, Page } from '../ui';

const pageSize = 50;
const actions: Record<string, string> = {
  'user.bootstrap': 'First administrator created', 'user.add': 'User added', 'user.update': 'User changed',
  'user.access': 'Organisation access changed', 'setting.update': 'Setting changed',
};

export function AuditPage() {
  const query = useInfiniteQuery({
    queryKey: ['audit'],
    initialPageParam: undefined as number | undefined,
    queryFn: ({ pageParam }) => unwrap(client.GET('/api/admin/audit', { params: { query: { before: pageParam } } })),
    getNextPageParam: (last) => (last.length < pageSize ? undefined : last.at(-1)?.id),
  });
  return (
    <Page title="Audit log" description="Changes to users, access and settings, newest first.">
      {query.error && <ErrorMessage error={query.error} retry={() => void query.refetch()} />}
      <Table.ScrollContainer minWidth={760}>
        <Table verticalSpacing="sm">
          <Table.Thead><Table.Tr><Table.Th>When</Table.Th><Table.Th>Who</Table.Th><Table.Th>What</Table.Th><Table.Th>Old value</Table.Th><Table.Th>New value</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>
            {query.data?.pages.flat().map((a) => (
              <Table.Tr key={a.id}>
                <Table.Td>{new Date(a.occurredAt).toLocaleString()}</Table.Td>
                <Table.Td>{a.user ?? 'System'}</Table.Td>
                <Table.Td>{actions[a.action] ?? a.action}: {a.subject}</Table.Td>
                <Table.Td className="value">{a.oldValue ?? '–'}</Table.Td>
                <Table.Td className="value">{a.newValue ?? '–'}</Table.Td>
              </Table.Tr>
            ))}
          </Table.Tbody>
        </Table>
      </Table.ScrollContainer>
      {query.hasNextPage && <Center><Button variant="default" loading={query.isFetchingNextPage} onClick={() => void query.fetchNextPage()}>Show older</Button></Center>}
    </Page>
  );
}

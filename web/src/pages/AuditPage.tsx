import { Button, Center, Group, NativeSelect, Table, Text, TextInput } from '@mantine/core';
import { keepPreviousData, useInfiniteQuery, useQuery } from '@tanstack/react-query';
import { useDebouncedValue } from '@mantine/hooks';
import { client, unwrap } from '../api';
import { dayStart, useTableState } from '../table';
import { ErrorMessage, Page } from '../ui';

const pageSize = 50;
const instant = (time: number | null) => (time === null ? undefined : new Date(time).toISOString());

/** The server filters, because this page only ever holds a part of the log. */
export function AuditPage() {
  const { params, change } = useTableState();
  const get = (name: string) => params.get(name) ?? '';
  const set = (name: string, value: string) => change((p) => (value ? p.set(name, value) : p.delete(name)));
  const [search] = useDebouncedValue(get('q').trim(), 300);
  const filter = {
    user: get('user') === '' || !Number.isFinite(Number(get('user'))) ? undefined : Number(get('user')), action: get('action') ? [get('action')] : undefined,
    from: instant(dayStart(params.get('from'))), until: instant(dayStart(params.get('to'), 1)), search: search || undefined,
  };
  const users = useQuery({ queryKey: ['users'], queryFn: () => unwrap(client.GET('/api/admin/users')) });
  const actions = useQuery({ queryKey: ['audit-actions'], queryFn: () => unwrap(client.GET('/api/admin/audit/actions')) });
  const label = (key: string) => actions.data?.find((a) => a.key === key)?.label ?? key;
  const query = useInfiniteQuery({
    queryKey: ['audit', filter],
    initialPageParam: undefined as number | undefined,
    queryFn: ({ pageParam }) => unwrap(client.GET('/api/admin/audit', { params: { query: { ...filter, before: pageParam } } })),
    getNextPageParam: (last) => (last.length < pageSize ? undefined : last.at(-1)?.id),
    placeholderData: keepPreviousData,
  });
  const rows = query.data?.pages.flat();
  const filters = ['q', 'user', 'action', 'from', 'to'];
  return (
    <Page title="Audit log" description="Changes to users, access and settings, newest first. The filters search the whole log.">
      <Group align="flex-end">
        <TextInput label="Search" placeholder="In all details" type="search" value={get('q')} onChange={(e) => set('q', e.currentTarget.value)} />
        <NativeSelect label="Who" value={get('user')} onChange={(e) => set('user', e.currentTarget.value)}
          data={[{ value: '', label: 'Everyone' }, { value: '0', label: 'System' }, ...(users.data ?? []).map((u) => ({ value: String(u.id), label: u.login }))]} />
        <NativeSelect label="What" value={get('action')} onChange={(e) => set('action', e.currentTarget.value)} data={[{ value: '', label: 'All changes' }, ...(actions.data ?? []).map((a) => ({ value: a.key, label: a.label }))]} />
        <TextInput label="From" type="date" value={get('from')} onChange={(e) => set('from', e.currentTarget.value)} />
        <TextInput label="To" type="date" value={get('to')} onChange={(e) => set('to', e.currentTarget.value)} />
        {filters.some(get) && <Button variant="subtle" onClick={() => change((p) => filters.forEach((f) => p.delete(f)))}>Clear all</Button>}
      </Group>
      {query.error && <ErrorMessage error={query.error} retry={() => void query.refetch()} />}
      <Table.ScrollContainer minWidth={760}>
        <Table verticalSpacing="sm">
          <Table.Thead><Table.Tr><Table.Th>When</Table.Th><Table.Th>Who</Table.Th><Table.Th>What</Table.Th><Table.Th>Old value</Table.Th><Table.Th>New value</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>
            {rows?.map((a) => (
              <Table.Tr key={a.id}>
                <Table.Td>{new Date(a.occurredAt).toLocaleString()}</Table.Td>
                <Table.Td>{a.user ?? 'System'}</Table.Td>
                <Table.Td>{label(a.action)}: {a.subject}</Table.Td>
                <Table.Td className="value">{a.oldValue ?? '–'}</Table.Td>
                <Table.Td className="value">{a.newValue ?? '–'}</Table.Td>
              </Table.Tr>
            ))}
            {rows?.length === 0 && <Table.Tr><Table.Td colSpan={5}><Text size="sm" c="dimmed">Nothing matches these filters.</Text></Table.Td></Table.Tr>}
          </Table.Tbody>
        </Table>
      </Table.ScrollContainer>
      {query.hasNextPage && <Center><Button variant="default" loading={query.isFetchingNextPage} onClick={() => void query.fetchNextPage()}>Show older</Button></Center>}
    </Page>
  );
}

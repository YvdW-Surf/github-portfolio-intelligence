import { Alert, Button, Card, Group, Stack, Switch, Table, Text, Title } from '@mantine/core';
import { IconBuilding } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router';
import { client, unwrap, useChange, type Organisation } from '../api';
import { Empty, ErrorMessage, Loaded, Page, formatDate } from '../ui';

const refresh = ['all-organisations', 'organisations', 'github', 'data'];

export function OrganisationsPage() {
  const query = useQuery({ queryKey: ['all-organisations'], queryFn: () => unwrap(client.GET('/api/admin/organisations')) });
  const update = useChange(({ id, isConnected, countsInTotals }: Pick<Organisation, 'id' | 'isConnected' | 'countsInTotals'>) =>
    unwrap(client.PUT('/api/admin/organisations/{id}', { params: { path: { id } }, body: { isConnected, countsInTotals } })), ...refresh);
  return (
    <Page title="Organisations" description="Choose which GitHub organisations are read. Disconnecting one stops the refresh and keeps its data.">
      <Connection />
      {update.error && <ErrorMessage error={update.error} />}
      <Loaded query={query}>
        {(list) => list.length === 0
          ? <Empty icon={IconBuilding} title="No organisations connected yet">Connect one above. Then give people access to it on the <Link to="/admin/users">Users</Link> page, including yourself.</Empty>
          : <Table.ScrollContainer minWidth={560}>
              <Table>
                <Table.Thead><Table.Tr><Table.Th>Organisation</Table.Th><Table.Th>Last complete synchronisation</Table.Th><Table.Th>Connected</Table.Th><Table.Th>Counts in portfolio totals</Table.Th></Table.Tr></Table.Thead>
                <Table.Tbody>
                  {list.map((o) => (
                    <Table.Tr key={o.id}>
                      <Table.Td>{o.login}</Table.Td>
                      <Table.Td>{o.lastSuccessfulSync ? formatDate(o.lastSuccessfulSync, true) : 'Never'}</Table.Td>
                      <Table.Td><Switch aria-label={`${o.login} is connected`} checked={o.isConnected} disabled={update.isPending} onChange={(e) => update.mutate({ ...o, isConnected: e.currentTarget.checked })} /></Table.Td>
                      <Table.Td><Switch aria-label={`${o.login} counts in totals`} checked={o.countsInTotals} disabled={update.isPending} onChange={(e) => update.mutate({ ...o, countsInTotals: e.currentTarget.checked })} /></Table.Td>
                    </Table.Tr>
                  ))}
                </Table.Tbody>
              </Table>
            </Table.ScrollContainer>}
      </Loaded>
    </Page>
  );
}

const soon = 14 * 24 * 3600 * 1000;

function Connection() {
  const query = useQuery({ queryKey: ['github'], queryFn: () => unwrap(client.GET('/api/admin/github')) });
  const connect = useChange((gitHubId: string) => unwrap(client.POST('/api/admin/organisations', { body: { gitHubId } })), ...refresh);
  return (
    <Card withBorder component="section" aria-labelledby="connection-title">
      <Title order={2} size="h4" id="connection-title" mb="xs">GitHub access</Title>
      <Loaded query={query}>
        {(c) => !c.isConfigured
          ? <Alert color="yellow" title="No GitHub token is configured">Create a personal access token and add it to the .env file. The steps are in docs/GITHUB_TOKEN_SETUP.md.</Alert>
          : c.problem
            ? <Alert color="red" title="GitHub does not accept the token">{c.problem}</Alert>
            : <Stack gap="sm">
                <Text>Reading as <b>{c.login}</b>. {c.expiresAt ? `The token expires on ${formatDate(c.expiresAt)}.` : 'The token does not expire.'}</Text>
                {c.expiresAt && new Date(c.expiresAt).getTime() - Date.now() < soon && <Alert color="yellow">The token expires soon. Replace it in time, or synchronisation stops.</Alert>}
                {c.missingScopes.length > 0 && <Alert color="yellow" title="The token may not read everything">Missing: {c.missingScopes.join(', ')}. Private data or projects can stay out of sight without an error.</Alert>}
                {connect.error && <ErrorMessage error={connect.error} />}
                {c.available.length > 0
                  ? <Group>{c.available.map((o) => <Button key={o.gitHubId} variant="default" loading={connect.isPending && connect.variables === o.gitHubId} onClick={() => connect.mutate(o.gitHubId)}>Connect {o.login}</Button>)}</Group>
                  : <Text size="sm" c="dimmed">All organisations this account belongs to are connected.</Text>}
              </Stack>}
      </Loaded>
    </Card>
  );
}

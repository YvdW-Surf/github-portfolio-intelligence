import { Table } from '@mantine/core';
import { IconBuilding } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import { client, unwrap } from '../api';
import { Empty, Loaded, Page } from '../ui';

export function OrganisationsPage() {
  const query = useQuery({ queryKey: ['all-organisations'], queryFn: () => unwrap(client.GET('/api/admin/organisations')) });
  return (
    <Page title="Organisations" description="GitHub organisations connected through the GitHub App.">
      <Loaded query={query}>
        {(list) => list.length === 0
          ? <Empty icon={IconBuilding} title="No organisations connected">Connecting organisations becomes available with GitHub discovery, in phase 4. You can already register the GitHub App by following docs/GITHUB_APP_SETUP.md.</Empty>
          : <Table>
              <Table.Thead><Table.Tr><Table.Th>Organisation</Table.Th><Table.Th>Last successful sync</Table.Th></Table.Tr></Table.Thead>
              <Table.Tbody>{list.map((o) => <Table.Tr key={o.id}><Table.Td>{o.login}</Table.Td><Table.Td>{o.lastSuccessfulSync ? new Date(o.lastSuccessfulSync).toLocaleString() : 'Never'}</Table.Td></Table.Tr>)}</Table.Tbody>
            </Table>}
      </Loaded>
    </Page>
  );
}

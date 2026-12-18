import { Button, Card, Checkbox, Group, Modal, NativeSelect, Stack, Table, Text, TextInput } from '@mantine/core';
import { useQuery } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { client, unwrap, useChange, type Organisation, type Role, type User } from '../api';
import { ErrorMessage, Loaded, Page } from '../ui';

const roles: { value: Role; label: string }[] = [
  { value: 'Viewer', label: 'Viewer: see and export' },
  { value: 'Editor', label: 'Editor: also configure' },
  { value: 'Administrator', label: 'Administrator: also manage users' },
];

export function UsersPage() {
  const users = useQuery({ queryKey: ['users'], queryFn: () => unwrap(client.GET('/api/admin/users')) });
  const organisations = useQuery({ queryKey: ['all-organisations'], queryFn: () => unwrap(client.GET('/api/admin/organisations')) });
  const [editing, setEditing] = useState<User>();
  return (
    <Page title="Users" description="Only people listed here can sign in. Every user, administrators included, also needs access to an organisation to see its data.">
      <AddUser />
      <Loaded query={users}>
        {(list) => (
          <Table.ScrollContainer minWidth={640}>
            <Table verticalSpacing="sm">
              <Table.Thead><Table.Tr><Table.Th>GitHub username</Table.Th><Table.Th>Role</Table.Th><Table.Th>Organisations</Table.Th><Table.Th>Last sign-in</Table.Th><Table.Th /></Table.Tr></Table.Thead>
              <Table.Tbody>
                {list.map((user) => (
                  <Table.Tr key={user.id}>
                    <Table.Td>{user.login}</Table.Td>
                    <Table.Td>{user.isActive ? user.role : <Text c="dimmed" span>No access ({user.role})</Text>}</Table.Td>
                    <Table.Td>{describeAccess(user, organisations.data ?? [])}</Table.Td>
                    <Table.Td>{user.lastSignInAt ? new Date(user.lastSignInAt).toLocaleString() : 'Never'}</Table.Td>
                    <Table.Td ta="right"><Button size="xs" variant="default" disabled={!organisations.data} onClick={() => setEditing(user)} aria-label={`Edit ${user.login}`}>Edit</Button></Table.Td>
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
        )}
      </Loaded>
      <Modal opened={editing !== undefined} onClose={() => setEditing(undefined)} title={`Edit ${editing?.login ?? ''}`}>
        {editing && <EditUser key={editing.id} user={editing} organisations={organisations.data ?? []} done={() => setEditing(undefined)} />}
      </Modal>
    </Page>
  );
}

function describeAccess(user: User, organisations: Organisation[]) {
  if (user.access.length === 0) return <Text c="dimmed" span>None</Text>;
  return user.access.map((a) => `${organisations.find((o) => o.id === a.organisationId)?.login ?? '...'}${a.includePrivate ? ' (with private)' : ''}`).join(', ');
}

function AddUser() {
  const [login, setLogin] = useState('');
  const [role, setRole] = useState<Role>('Viewer');
  const add = useChange((body: { login: string; role: Role }) => unwrap(client.POST('/api/admin/users', { body })), 'users');
  const submit = (e: FormEvent) => { e.preventDefault(); add.mutate({ login, role }, { onSuccess: () => setLogin('') }); };
  return (
    <Card withBorder component="form" onSubmit={submit}>
      <Stack gap="sm">
        <Group align="flex-end">
          <TextInput label="GitHub username" value={login} onChange={(e) => setLogin(e.currentTarget.value)} required autoComplete="off" />
          <NativeSelect label="Role" data={roles} value={role} onChange={(e) => setRole(e.currentTarget.value as Role)} />
          <Button type="submit" loading={add.isPending}>Add user</Button>
        </Group>
        {add.error && <ErrorMessage error={add.error} />}
      </Stack>
    </Card>
  );
}

type Level = 'none' | 'public' | 'private';

function EditUser({ user, organisations, done }: { user: User; organisations: Organisation[]; done: () => void }) {
  const [role, setRole] = useState(user.role);
  const [isActive, setActive] = useState(user.isActive);
  const [grants, setGrants] = useState(new Map(user.access.map((a) => [a.organisationId, a.includePrivate])));
  const params = { path: { id: user.id } };
  const save = useChange(async () => {
    const access = [...grants].map(([organisationId, includePrivate]) => ({ organisationId, includePrivate }));
    if (JSON.stringify(access) !== JSON.stringify(user.access)) await unwrap(client.PUT('/api/admin/users/{id}/access', { params, body: { access } }));
    // Last, because this can remove the rights needed for the change above.
    if (role !== user.role || isActive !== user.isActive) await unwrap(client.PUT('/api/admin/users/{id}', { params, body: { role, isActive } }));
  }, 'users', 'organisations', 'session');
  const grant = (id: number, level: Level) => setGrants((old) => {
    const next = new Map(old);
    if (level === 'none') next.delete(id); else next.set(id, level === 'private');
    return next;
  });
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate(undefined, { onSuccess: done }); }}>
      <Stack>
        <NativeSelect label="Role" data={roles} value={role} onChange={(e) => setRole(e.currentTarget.value as Role)} />
        <Checkbox label="May sign in" checked={isActive} onChange={(e) => setActive(e.currentTarget.checked)} />
        {organisations.length === 0 && <Text size="sm" c="dimmed">No organisations are connected yet.</Text>}
        {organisations.map((o) => (
          <NativeSelect key={o.id} label={`Access to ${o.login}`} value={grants.has(o.id) ? (grants.get(o.id) ? 'private' : 'public') : 'none'}
            onChange={(e) => grant(o.id, e.currentTarget.value as Level)}
            data={[{ value: 'none', label: 'No access' }, { value: 'public', label: 'Public data only' }, { value: 'private', label: 'Public and private data' }]} />
        ))}
        {save.error && <ErrorMessage error={save.error} />}
        <Group justify="flex-end"><Button variant="default" onClick={done}>Cancel</Button><Button type="submit" loading={save.isPending}>Save</Button></Group>
      </Stack>
    </form>
  );
}

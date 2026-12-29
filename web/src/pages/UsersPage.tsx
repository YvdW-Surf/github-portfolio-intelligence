import { Box, Button, Card, Checkbox, Group, Modal, NativeSelect, Stack, Text, TextInput } from '@mantine/core';
import { useQuery } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { client, unwrap, useChange, type Organisation, type ProjectChoice, type Role, type User } from '../api';
import { ErrorMessage, Loaded, Page } from '../ui';
import { DataTable, moment, useTableState } from '../table';

const roles: { value: Role; label: string }[] = [
  { value: 'Viewer', label: 'Viewer: see and export' },
  { value: 'Editor', label: 'Editor: also configure' },
  { value: 'Administrator', label: 'Administrator: also manage users' },
];

export function UsersPage() {
  const users = useQuery({ queryKey: ['users'], queryFn: () => unwrap(client.GET('/api/admin/users')) });
  const organisations = useQuery({ queryKey: ['all-organisations'], queryFn: () => unwrap(client.GET('/api/admin/organisations')) });
  const projects = useQuery({ queryKey: ['project-choices'], queryFn: () => unwrap(client.GET('/api/admin/projects')) });
  const [editing, setEditing] = useState<User>();
  const state = useTableState();
  return (
    <Page title="Users" description="Only people listed here can sign in. Every user, administrators included, also needs access to an organisation to see its data.">
      <AddUser />
      <Loaded query={users}>
        {(list) => (
          <DataTable rows={list} rowKey={(user) => user.id} state={state} minWidth={640} columns={[
            { key: 'user', label: 'User', sort: (user) => user.login, cell: (user) => user.login },
            { key: 'role', label: 'Role', sort: (user) => (user.isActive ? user.role : `No access ${user.role}`), cell: (user) => (user.isActive ? user.role : <Text c="dimmed" span>No access ({user.role})</Text>) },
            { key: 'organisations', label: 'Organisations', sort: (user) => user.access.length, cell: (user) => describeAccess(user, organisations.data ?? [], projects.data ?? []) },
            { key: 'signin', label: 'Last sign-in', sort: (user) => moment(user.lastSignInAt), cell: (user) => (user.lastSignInAt ? new Date(user.lastSignInAt).toLocaleString() : 'Never') },
            { key: 'edit', label: '', right: true, cell: (user) => <Button size="xs" variant="default" disabled={!organisations.data || !projects.data} onClick={() => setEditing(user)} aria-label={`Edit ${user.login}`}>Edit</Button> },
          ]} />
        )}
      </Loaded>
      <Modal opened={editing !== undefined} onClose={() => setEditing(undefined)} title={`Edit ${editing?.login ?? ''}`}>
        {editing && <EditUser key={editing.id} user={editing} organisations={organisations.data ?? []} projects={projects.data ?? []} done={() => setEditing(undefined)} />}
      </Modal>
    </Page>
  );
}

function describeAccess(user: User, organisations: Organisation[], projects: ProjectChoice[]) {
  if (user.access.length === 0) return <Text c="dimmed" span>None</Text>;
  return user.access.map((a) => {
    const present = projects.filter((p) => p.organisationId === a.organisationId && !p.isMissing);
    const extent = a.projects ? `: ${present.filter((p) => a.projects!.includes(p.id)).length} of ${present.length} projects` : a.includePrivate ? ' (with private)' : '';
    return `${organisations.find((o) => o.id === a.organisationId)?.login ?? '...'}${extent}`;
  }).join(', ');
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

type Level = 'none' | 'public' | 'private' | 'selected';

/** The projects of one organisation to choose from. */
function Projects({ organisation, projects, chosen, change }: { organisation: string; projects: ProjectChoice[]; chosen: ReadonlySet<number>; change: (id: number, on: boolean) => void }) {
  const [search, setSearch] = useState('');
  const label = (p: ProjectChoice) => {
    const notes = [p.isPrivate && 'private', p.isClosed && 'closed', p.isMissing && 'no longer on GitHub'].filter(Boolean);
    return notes.length > 0 ? `${p.title} (${notes.join(', ')})` : p.title;
  };
  // A project that left GitHub is only listed while it is chosen, so that it can be taken out.
  const offered = projects.filter((p) => !p.isMissing || chosen.has(p.id));
  const shown = offered.filter((p) => label(p).toLowerCase().includes(search.trim().toLowerCase()));
  return (
    <Stack gap="xs" role="group" aria-label={`Projects of ${organisation}`} pl="md">
      {offered.length > 6 && <TextInput size="xs" aria-label={`Find a project of ${organisation}`} placeholder="Find a project" value={search} onChange={(e) => setSearch(e.currentTarget.value)}
        onKeyDown={(e) => { if (e.key === 'Enter') e.preventDefault(); }} />}
      <Box mah={240} style={{ overflowY: 'auto' }}>
        <Stack gap={6} p={4}>
          {shown.map((p) => <Checkbox key={p.id} size="sm" label={label(p)} checked={chosen.has(p.id)} onChange={(e) => change(p.id, e.currentTarget.checked)} />)}
          {shown.length === 0 && <Text size="sm" c="dimmed">{offered.length === 0 ? 'No projects were found in this organisation yet.' : 'No project matches.'}</Text>}
        </Stack>
      </Box>
      <Text size="xs" c="dimmed">{offered.filter((p) => chosen.has(p.id)).length} of {offered.length} chosen. Shows all cards of these projects, private ones included, and the public repositories linked to them. New projects stay hidden until you choose them.</Text>
    </Stack>
  );
}

function EditUser({ user, organisations, projects, done }: { user: User; organisations: Organisation[]; projects: ProjectChoice[]; done: () => void }) {
  const [role, setRole] = useState(user.role);
  const [isActive, setActive] = useState(user.isActive);
  const [levels, setLevels] = useState(new Map<number, Level>(user.access.map((a) => [a.organisationId, a.projects ? 'selected' : a.includePrivate ? 'private' : 'public'])));
  // Kept apart from the level, so that trying another level does not lose the choice.
  const [chosen, setChosen] = useState<ReadonlySet<number>>(new Set(user.access.flatMap((a) => a.projects ?? [])));
  const params = { path: { id: user.id } };
  const save = useChange(async () => {
    const access = [...levels].filter(([, level]) => level !== 'none').map(([organisationId, level]) => ({ organisationId, includePrivate: level === 'private',
      projects: level === 'selected' ? projects.filter((p) => p.organisationId === organisationId && chosen.has(p.id)).map((p) => p.id).sort((a, b) => a - b) : null }));
    if (JSON.stringify(access) !== JSON.stringify(user.access)) await unwrap(client.PUT('/api/admin/users/{id}/access', { params, body: { access } }));
    // Last, because this can remove the rights needed for the change above.
    if (role !== user.role || isActive !== user.isActive) await unwrap(client.PUT('/api/admin/users/{id}', { params, body: { role, isActive } }));
  }, 'users', 'organisations', 'session');
  const choose = (id: number, on: boolean) => setChosen((old) => {
    const next = new Set(old);
    if (on) next.add(id); else next.delete(id);
    return next;
  });
  return (
    <form onSubmit={(e) => { e.preventDefault(); save.mutate(undefined, { onSuccess: done }); }}>
      <Stack>
        <NativeSelect label="Role" data={roles} value={role} onChange={(e) => setRole(e.currentTarget.value as Role)} />
        <Checkbox label="May sign in" checked={isActive} onChange={(e) => setActive(e.currentTarget.checked)} />
        {organisations.length === 0 && <Text size="sm" c="dimmed">No organisations are connected yet.</Text>}
        {organisations.map((o) => (
          <Stack key={o.id} gap="xs">
            <NativeSelect label={`Access to ${o.login}`} value={levels.get(o.id) ?? 'none'}
              onChange={(e) => { const level = e.currentTarget.value as Level; setLevels((old) => new Map(old).set(o.id, level)); }}
              data={[{ value: 'none', label: 'No access' }, { value: 'selected', label: 'Selected projects' }, { value: 'public', label: 'Public data only' }, { value: 'private', label: 'Public and private data' }]} />
            {levels.get(o.id) === 'selected' && <Projects organisation={o.login} projects={projects.filter((p) => p.organisationId === o.id)} chosen={chosen} change={choose} />}
          </Stack>
        ))}
        {save.error && <ErrorMessage error={save.error} />}
        <Group justify="flex-end"><Button variant="default" onClick={done}>Cancel</Button><Button type="submit" loading={save.isPending}>Save</Button></Group>
      </Stack>
    </form>
  );
}

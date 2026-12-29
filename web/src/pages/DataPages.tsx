import { Alert, Anchor, Badge, Button, Group, NativeSelect, Stack, Table, Text, TextInput, Title } from '@mantine/core';
import { IconFolders, IconGitFork, IconTopologyStar3 } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { Link } from 'react-router';
import { client, unwrap, useChange, useDiscoveryReport, useProjects, useRelationships, useRepositories, type Project, type Relationship, type Repository } from '../api';
import { CiLabel, Empty, ErrorMessage, Loaded, Page, ciLabels, formatDate, number, plural } from '../ui';
import { isoDate } from '../csv';
import { DataTable, moment, path, useTableState, type Column } from '../table';
import { ViewsMenu } from '../views';
import { HealthCell, bandLabels, bandOf, roleLabels, useHealth } from './HealthPages';

/** The filters above a table. They live in the address with the filters and sorting of its columns, so a view can be shared. */
function useFilters() {
  const state = useTableState();
  const get = (name: string) => state.params.get(name) ?? '';
  const set = (name: string, value: string) => state.change((p) => (value ? p.set(name, value) : p.delete(name)));
  return { get, set, state };
}

type Filters = ReturnType<typeof useFilters>;
const distinct = (values: string[]) => [...new Set(values)].sort((a, b) => a.localeCompare(b));

function FilterBar({ filters, organisations, children }: { filters: Filters; organisations?: string[]; children?: ReactNode }) {
  return (
    <Group align="flex-end">
      <TextInput label="Search" placeholder="In all details" type="search" value={filters.get('q')} onChange={(e) => filters.set('q', e.currentTarget.value)} />
      {organisations && <Choice filters={filters} name="org" label="Organisation" all="All organisations" options={organisations.map((o) => ({ value: o, label: o }))} />}
      {children}
    </Group>
  );
}

function Choice({ filters, name, label, all, options }: { filters: Filters; name: string; label: string; all: string; options: { value: string; label: string }[] }) {
  return <NativeSelect label={label} value={filters.get(name)} onChange={(e) => filters.set(name, e.currentTarget.value)} data={[{ value: '', label: all }, ...options]} />;
}

const options = (values: string[]) => distinct(values).map((value) => ({ value, label: value }));

const PrivateLabel = () => <Badge size="sm" variant="outline" color="gray">Private</Badge>;
const MissingLabel = ({ since }: { since: string }) => <Badge size="sm" color="yellow" variant="light">Not found since {formatDate(since)}</Badge>;

/** Organisations that an administrator left out of portfolio totals. */
function useLeftOut() {
  const organisations = useQuery({ queryKey: ['organisations'], queryFn: () => unwrap(client.GET('/api/organisations')) });
  return new Set(organisations.data?.filter((o) => !o.countsInTotals).map((o) => o.login));
}

const states: Record<string, string> = { open: 'Open', closed: 'Closed' };
const countedScope = [{ value: 'counted', label: 'Only what counts in totals' }];

export function ProjectsPage() {
  const query = useProjects();
  const filters = useFilters();
  const left = useLeftOut();
  return (
    <Page title="Projects" actions={<ViewsMenu />} description="GitHub project boards with the number of cards in each status, including archived cards. The largest boards come first.">
      <Loaded query={query}>
        {(all) => {
          if (all.length === 0) return <Empty icon={IconFolders} title="No projects found">The connected organisations have no projects you may see.</Empty>;
          // The same rule as the open projects on the Portfolio page.
          const counted = (p: Project) => !p.isClosed && !p.missingSince && !left.has(p.organisation);
          const rows = all.filter((p) => (!filters.get('org') || p.organisation === filters.get('org')) && (!filters.get('scope') || counted(p)))
            .sort((a, b) => b.items - a.items || a.title.localeCompare(b.title));
          const stateOf = (p: Project) => (p.isClosed ? 'closed' : 'open');
          const columns: Column<Project>[] = [
            { key: 'project', label: 'Project', sort: (p) => p.title, filter: { type: 'text', text: (p) => [p.title, p.organisation, `#${p.number}`] }, cell: (p) => <>
              <Anchor component={Link} to={`/projects/${p.id}`}>{p.title}</Anchor>
              <Group gap={6}><Text size="xs" c="dimmed">{p.organisation} #{p.number}</Text>{p.isPrivate && <PrivateLabel />}{p.missingSince && <MissingLabel since={p.missingSince} />}</Group>
            </> },
            { key: 'state', label: 'State', sort: (p) => states[stateOf(p)], filter: { type: 'choice', values: (p) => [stateOf(p)], options: Object.entries(states).map(([value, label]) => ({ value, label })) }, cell: (p) => states[stateOf(p)] },
            { key: 'status', label: 'Cards by status', filter: { type: 'choice', values: (p) => p.statuses.filter((s) => s.items > 0).map((s) => s.name), options: options(all.flatMap((p) => p.statuses.filter((s) => s.items > 0).map((s) => s.name))) }, cell: (p) => (
              <Text size="sm">
                {p.statuses.map((s) => `${s.name}${s.isCurrent ? '' : ' (removed)'} ${number(s.items)}`).join(' · ')}
                {p.withoutStatus > 0 && `${p.statuses.length ? ' · ' : ''}No status ${number(p.withoutStatus)}`}
              </Text>
            ) },
            { key: 'cards', label: 'Cards', right: true, sort: (p) => p.items, filter: { type: 'number', value: (p) => p.items }, cell: (p) => <>{number(p.items)}<Text size="xs" c="dimmed">{number(p.archivedItems)} archived</Text></> },
            { key: 'repositories', label: 'Repositories', right: true, sort: (p) => p.repositories, filter: { type: 'number', value: (p) => p.repositories }, cell: (p) => <Anchor component={Link} to={`/relationships?project=${p.id}&state=Confirmed`}>{number(p.repositories)}</Anchor> },
            { key: 'changed', label: 'Last change', sort: (p) => moment(p.updatedAt), filter: { type: 'date', value: (p) => p.updatedAt }, cell: (p) => formatDate(p.updatedAt) },
          ];
          return (
            <>
              <FilterBar filters={filters} organisations={distinct(all.map((p) => p.organisation))}>
                <Choice filters={filters} name="scope" label="Show" all="Everything" options={countedScope} />
              </FilterBar>
              <DataTable columns={columns} rows={rows} rowKey={(p) => p.id} state={filters.state} minWidth={860} clears={['q', 'org', 'scope']} count={{ total: all.length, one: 'project' }}
                search={(p) => [p.title, p.description, `#${p.number}`, p.organisation, path(p.url), states[stateOf(p)], p.isPrivate ? 'Private' : null, ...p.statuses.map((s) => s.name)]}
                exported={{ name: 'projects', columns: [
                  ['Organisation', (p) => p.organisation], ['Number', (p) => p.number], ['Project', (p) => p.title], ['Private', (p) => p.isPrivate], ['Closed', (p) => p.isClosed],
                  ['Cards', (p) => p.items], ['Archived cards', (p) => p.archivedItems], ['Repositories', (p) => p.repositories], ['Last change', (p) => isoDate(p.updatedAt)],
                  ['Cards by status', (p) => p.statuses.filter((s) => s.items > 0).map((s) => `${s.name} ${s.items}`).join('; ')], ['Address', (p) => p.url],
                ] }} />
            </>
          );
        }}
      </Loaded>
    </Page>
  );
}


export function RepositoriesPage({ canEdit }: { canEdit: boolean }) {
  const query = useRepositories();
  const health = useHealth();
  const scores = new Map((health.data ?? []).map((h) => [h.repositoryId, h]));
  const filters = useFilters();
  const left = useLeftOut();
  return (
    <Page title="Repositories" actions={<ViewsMenu />} description="Health, activity, releases and CI state. Every health score opens into its calculation. Commits by bots, such as Renovate, do not count as activity by people.">
      <Loaded query={query}>
        {(all) => {
          if (all.length === 0) return <Empty icon={IconGitFork} title="No repositories found">The connected organisations have no repositories you may see.</Empty>;
          const counted = (r: Repository) => !r.isArchived && r.role !== 'Fork' && !r.missingSince && !left.has(r.organisation);
          const rows = all.filter((r) => (!filters.get('org') || r.organisation === filters.get('org')) && (!filters.get('role') || r.role === filters.get('role')) && (!filters.get('scope') || counted(r)));
          const score = (r: Repository) => scores.get(r.id)?.score ?? null;
          const labels = (of: Record<string, readonly [string, ...unknown[]]>) => Object.entries(of).map(([value, [label]]) => ({ value, label }));
          // The worst state first, as in the list of labels. The alphabet says nothing here.
          const severity = Object.keys(ciLabels);
          const columns: Column<Repository>[] = [
            { key: 'repository', label: 'Repository', sort: (r) => r.name, filter: { type: 'text', text: (r) => [r.organisation, r.name, r.language] }, cell: (r) => <>
              <Anchor component={Link} to={`/repositories/${r.id}`}>{r.name}</Anchor>
              <Group gap={6}>
                <Text size="xs" c="dimmed">{[r.organisation, r.language].filter(Boolean).join(' · ')}</Text>
                {r.role !== 'Code' && <Badge size="sm" variant="light" color="gray">{roleLabels[r.role]}</Badge>}
                {r.isPrivate && <PrivateLabel />}{r.isArchived && <Badge size="sm" variant="light" color="gray">Archived</Badge>}{r.missingSince && <MissingLabel since={r.missingSince} />}
              </Group>
            </> },
            { key: 'health', label: 'Health', sort: score, filter: { type: 'choice', values: (r) => [bandOf(score(r))], options: labels(bandLabels) }, cell: (r) => <HealthCell repository={r} health={scores.get(r.id)} canEdit={canEdit} /> },
            { key: 'ci', label: 'CI', sort: (r) => (r.ci ? severity.indexOf(r.ci) : null), filter: { type: 'choice', values: (r) => (r.ci ? [r.ci] : []), options: labels(ciLabels) }, cell: (r) => (r.ci ? <CiLabel state={r.ci} /> : <Text size="sm" c="dimmed">Not read</Text>) },
            { key: 'commit', label: 'Last commit by a person', sort: (r) => moment(r.lastHumanCommitAt), filter: { type: 'date', value: (r) => r.lastHumanCommitAt }, cell: (r) => (r.lastHumanCommitAt ? formatDate(r.lastHumanCommitAt) : r.lastCommitAt ? <>Only bots recently<Text size="xs" c="dimmed">last: {formatDate(r.lastCommitAt)}</Text></> : 'No commits') },
            { key: 'release', label: 'Latest release', sort: (r) => moment(r.latestReleaseAt), filter: { type: 'date', value: (r) => r.latestReleaseAt }, cell: (r) => (r.latestReleaseAt ? <>{r.latestRelease}<Text size="xs" c="dimmed">{formatDate(r.latestReleaseAt)}</Text></> : r.latestTag ? <>None<Text size="xs" c="dimmed">latest tag: {r.latestTag}</Text></> : 'None') },
            { key: 'issues', label: 'Open issues', right: true, sort: (r) => r.openIssues, filter: { type: 'number', value: (r) => r.openIssues }, cell: (r) => number(r.openIssues) },
            { key: 'pulls', label: 'Open pull requests', right: true, sort: (r) => r.openPullRequests, filter: { type: 'number', value: (r) => r.openPullRequests }, cell: (r) => number(r.openPullRequests) },
            { key: 'projects', label: 'Projects', right: true, sort: (r) => r.projects, filter: { type: 'number', value: (r) => r.projects }, cell: (r) => (r.projects > 0 ? <Anchor component={Link} to={`/relationships?repository=${r.id}`}>{number(r.projects)}</Anchor> : 0) },
          ];
          return (
            <>
              <FilterBar filters={filters} organisations={distinct(all.map((r) => r.organisation))}>
                <Choice filters={filters} name="role" label="Kind" all="All kinds" options={Object.entries(roleLabels).map(([value, label]) => ({ value, label }))} />
                <Choice filters={filters} name="scope" label="Show" all="Everything" options={countedScope} />
              </FilterBar>
              <DataTable columns={columns} rows={rows} rowKey={(r) => r.id} state={filters.state} minWidth={1080} clears={['q', 'org', 'role', 'scope']} count={{ total: all.length, one: 'repository', many: 'repositories' }}
                search={(r) => [r.name, r.description, r.language, r.organisation, path(r.url), roleLabels[r.role], r.latestRelease, r.latestTag, r.ci && ciLabels[r.ci][0], bandLabels[bandOf(score(r))][0],
                  r.isPrivate ? 'Private' : null, r.isArchived ? 'Archived' : null, ...r.topics]}
                exported={{ name: 'repositories', columns: [
                  ['Organisation', (r) => r.organisation], ['Repository', (r) => r.name], ['Role', (r) => roleLabels[r.role]], ['Private', (r) => r.isPrivate], ['Archived', (r) => r.isArchived],
                  ['Health', score], ['Health incomplete', (r) => scores.get(r.id)?.isIncomplete ?? null], ['CI', (r) => r.ci],
                  ['Last commit by a person', (r) => isoDate(r.lastHumanCommitAt)], ['Last commit', (r) => isoDate(r.lastCommitAt)],
                  ['Latest release', (r) => r.latestRelease], ['Released', (r) => isoDate(r.latestReleaseAt)], ['Latest tag', (r) => r.latestTag],
                  ['Open issues', (r) => r.openIssues], ['Open pull requests', (r) => r.openPullRequests], ['Projects', (r) => r.projects], ['Language', (r) => r.language],
                  ['Topics', (r) => r.topics.join('; ')], ['Not found since', (r) => isoDate(r.missingSince)], ['Address', (r) => r.url],
                ] }} />
            </>
          );
        }}
      </Loaded>
    </Page>
  );
}

const stateColors = { Confirmed: 'green', Inferred: 'yellow', Rejected: 'gray' } as const;

function evidence(r: Relationship) {
  return [r.isLinked && 'linked on GitHub', r.itemCount > 0 && plural(r.itemCount, 'card'), r.inferredReferences > 0 && plural(r.inferredReferences, 'reference'),
    r.decision === 'Added' && 'added by hand', r.decision === 'Confirmed' && 'confirmed by hand', r.decision === 'Rejected' && 'rejected by hand'].filter(Boolean).join(', ');
}

export function RelationshipsPage({ canEdit }: { canEdit: boolean }) {
  const query = useRelationships();
  const projects = useProjects();
  const repositories = useRepositories();
  const filters = useFilters();
  const decide = useChange(({ projectId, repositoryId, decision }: Pick<Relationship, 'projectId' | 'repositoryId' | 'decision'>) =>
    unwrap(client.PUT('/api/relationships/{projectId}/{repositoryId}', { params: { path: { projectId, repositoryId } }, body: { decision } })), 'data');
  const { projectId, repositoryId } = { projectId: Number(filters.get('project')), repositoryId: Number(filters.get('repository')) };
  return (
    <Page title="Relationships" actions={<ViewsMenu />} description="Which repositories belong to which projects. References between issues only suggest a relationship; a person confirms it.">
      {decide.error && <ErrorMessage error={decide.error} />}
      <Loaded query={query}>
        {(all) => {
          const rows = all.filter((r) => (!projectId || r.projectId === projectId) && (!repositoryId || r.repositoryId === repositoryId));
          const projectOf = new Map((projects.data ?? []).map((p) => [p.id, p]));
          const repositoryOf = new Map((repositories.data ?? []).map((r) => [r.id, r]));
          const change = (r: Relationship, decision: Relationship['decision']) => decide.mutate({ projectId: r.projectId, repositoryId: r.repositoryId, decision });
          const name = (r: Relationship) => `${r.projectTitle} and ${r.repositoryName}`;
          const conflict = 'Rejected here, but GitHub still shows it';
          const columns: Column<Relationship>[] = [
            { key: 'projectName', label: 'Project', sort: (r) => r.projectTitle, filter: { type: 'text', text: (r) => [r.projectTitle] }, cell: (r) => r.projectTitle },
            { key: 'repositoryName', label: 'Repository', sort: (r) => r.repositoryName, filter: { type: 'text', text: (r) => [r.repositoryName] }, cell: (r) => r.repositoryName },
            { key: 'state', label: 'State', sort: (r) => r.state, filter: { type: 'choice', values: (r) => [r.state], options: Object.keys(stateColors).map((s) => ({ value: s, label: s })) }, cell: (r) => <Badge variant="light" color={stateColors[r.state]} miw="max-content">{r.state}</Badge> },
            { key: 'why', label: 'Why', sort: evidence, filter: { type: 'text', text: (r) => [evidence(r), r.hasConflict ? conflict : null] }, cell: (r) => <>{evidence(r)}{r.hasConflict && <Text size="xs" c="var(--state-warning)">{conflict}</Text>}</> },
            ...(canEdit ? [{ key: 'decision', label: 'Decision', cell: (r: Relationship) => (
              <Group gap="xs" wrap="nowrap">
                {r.decision === 'None'
                  ? <>
                      {r.state === 'Inferred' && <Button size="compact-sm" variant="light" aria-label={`Confirm ${name(r)}`} onClick={() => change(r, 'Confirmed')}>Confirm</Button>}
                      <Button size="compact-sm" variant="default" aria-label={`Reject ${name(r)}`} onClick={() => change(r, 'Rejected')}>Reject</Button>
                    </>
                  : <Button size="compact-sm" variant="default" aria-label={`Undo the decision on ${name(r)}`} onClick={() => change(r, 'None')}>Undo</Button>}
              </Group>
            ) }] : []),
          ];
          const canAdd = canEdit && projectId > 0 && repositoryId > 0 && !all.some((r) => r.projectId === projectId && r.repositoryId === repositoryId);
          return (
            <>
              <FilterBar filters={filters}>
                <Choice filters={filters} name="project" label="Project" all="All projects" options={(projects.data ?? []).map((p) => ({ value: String(p.id), label: `${p.title} (${p.organisation} #${p.number})` }))} />
                <Choice filters={filters} name="repository" label="Repository" all="All repositories" options={(repositories.data ?? []).map((r) => ({ value: String(r.id), label: `${r.organisation}/${r.name}` }))} />
                {canAdd && <Button loading={decide.isPending} onClick={() => decide.mutate({ projectId, repositoryId, decision: 'Added' })}>Add this relationship</Button>}
              </FilterBar>
              {canEdit && <Text size="sm" c="dimmed">To add a relationship, choose a project and a repository that are not related yet.</Text>}
              {all.length === 0
                ? <Empty icon={IconTopologyStar3} title="No relationships found">They appear when boards contain issues from repositories, or when repositories are linked to a project.</Empty>
                : <DataTable columns={columns} rows={rows} rowKey={(r) => `${r.projectId}-${r.repositoryId}`} state={filters.state} minWidth={760} clears={['q', 'project', 'repository']} count={{ total: all.length, one: 'relationship' }}
                    search={(r) => { const p = projectOf.get(r.projectId), x = repositoryOf.get(r.repositoryId); return [r.projectTitle, r.repositoryName, r.state, evidence(r), r.hasConflict ? conflict : null,
                      p?.organisation, p?.description, p && `#${p.number}`, x?.organisation, x?.description, x?.language, ...(x?.topics ?? [])]; }}
                    exported={{ name: 'relationships', columns: [['Project', (r) => r.projectTitle], ['Repository', (r) => r.repositoryName], ['State', (r) => r.state], ['Why', evidence]] }} />}
            </>
          );
        }}
      </Loaded>
    </Page>
  );
}

export function ReportPage() {
  const query = useDiscoveryReport();
  const sync = useQuery({ queryKey: ['sync'], queryFn: () => unwrap(client.GET('/api/sync')) });
  const rows: [string, (r: NonNullable<typeof query.data>[number]) => ReactNode][] = [
    ['Last complete synchronisation', (r) => (r.lastSuccessfulSync ? formatDate(r.lastSuccessfulSync, true) : 'Never')],
    ['Last full check', (r) => (r.lastFullSync ? formatDate(r.lastFullSync, true) : 'Never')],
    ['Connected', (r) => (r.isConnected ? 'Yes' : 'No, data is kept but not refreshed')],
    ['Private data', (r) => (r.selectedProjectsOnly ? 'Only the projects chosen for you' : r.includesPrivate ? 'Included' : 'Not visible to you')],
    ['Repositories', (r) => number(r.repositories)], ['of which private', (r) => number(r.privateRepositories)], ['of which archived', (r) => number(r.archivedRepositories)],
    ['of which forks', (r) => number(r.forks)], ['of which empty', (r) => number(r.emptyRepositories)],
    ['Projects', (r) => number(r.projects)], ['of which closed', (r) => number(r.closedProjects)],
    ['Cards on boards', (r) => number(r.boardItems)], ['of which archived cards', (r) => number(r.archivedBoardItems)], ['of which unreadable', (r) => number(r.unreadableBoardItems)],
    ['of which with status history from GitHub', (r) => number(r.cardsWithHistory)],
    ['of which the current status differs from that history', (r) => number(r.cardsDifferingFromHistory)],
    ['Issues', (r) => number(r.issues)], ['Pull requests', (r) => number(r.pullRequests)], ['Creation date unreliable (imported)', (r) => number(r.unreliableCreationDates)],
    ['Workflows', (r) => number(r.workflows)], ['Releases', (r) => number(r.releases)], ['No longer found on GitHub', (r) => number(r.missing)],
  ];
  return (
    <Page title="Discovery report" description="What was found on GitHub, and what could not be read.">
      <Alert variant="light" color="blue">Repositories and projects that the GitHub token cannot see are unknown to this application, so they cannot be listed or counted here.</Alert>
      <Loaded query={query}>
        {(list) => (
          <Table.ScrollContainer minWidth={200 + 150 * list.length}>
            <Table>
              <Table.Thead><Table.Tr><Table.Th>Found</Table.Th>{list.map((r) => <Table.Th key={r.organisation} ta="right">{r.organisation}</Table.Th>)}</Table.Tr></Table.Thead>
              <Table.Tbody>
                {rows.map(([label, value]) => (
                  <Table.Tr key={label}>
                    <Table.Th scope="row" fw={label.startsWith('of which') ? 400 : 600} pl={label.startsWith('of which') ? 'xl' : undefined}>{label}</Table.Th>
                    {list.map((r) => <Table.Td key={r.organisation} ta="right">{value(r)}</Table.Td>)}
                  </Table.Tr>
                ))}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
        )}
      </Loaded>
      <Stack gap="xs" component="section">
        <Title order={2} size="h4">Messages of the latest synchronisation</Title>
        <Loaded query={sync}>
          {({ latest }) => !latest ? <Text>There has been no synchronisation yet.</Text> : (
            <>
              {latest.messages.length === 0 && latest.hiddenMessages === 0 && <Text>No problems were reported.</Text>}
              {latest.hiddenMessages > 0 && <Text size="sm" c="dimmed">{plural(latest.hiddenMessages, 'message')} about data you may not see.</Text>}
              {latest.messages.length > 0 && (
                <Table>
                  <Table.Thead><Table.Tr><Table.Th>Part</Table.Th><Table.Th>Message</Table.Th></Table.Tr></Table.Thead>
                  <Table.Tbody>{latest.messages.map((m, i) => <Table.Tr key={i}><Table.Td>{m.subject}</Table.Td><Table.Td>{m.message}</Table.Td></Table.Tr>)}</Table.Tbody>
                </Table>
              )}
            </>
          )}
        </Loaded>
      </Stack>
    </Page>
  );
}

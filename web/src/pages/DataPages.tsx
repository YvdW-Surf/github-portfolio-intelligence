import { Alert, Anchor, Badge, Button, Card, Group, NativeSelect, SimpleGrid, Stack, Table, Text, TextInput, Title } from '@mantine/core';
import { IconFolders, IconGitFork, IconTopologyStar3 } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { Link, useSearchParams } from 'react-router';
import { client, unwrap, useChange, useDiscoveryReport, useProjects, useRelationships, useRepositories, type Relationship, type Repository } from '../api';
import { CiLabel, Empty, ErrorMessage, Loaded, Page, ciLabels, formatDate, number, plural } from '../ui';
import { BandLabel, HealthCell, bandLabels, bandOf, roleLabels, useHealth, type HealthBand } from './HealthPages';

/** Filters live in the address, so a view can be shared. */
function useFilters() {
  const [params, setParams] = useSearchParams();
  const get = (name: string) => params.get(name) ?? '';
  const set = (name: string, value: string) => setParams((old) => {
    const next = new URLSearchParams(old);
    if (value) next.set(name, value); else next.delete(name);
    return next;
  }, { replace: true });
  return { get, set };
}

type Filters = ReturnType<typeof useFilters>;
const contains = (text: string, ...fields: (string | null | undefined)[]) => fields.some((f) => f?.toLowerCase().includes(text.trim().toLowerCase()));
const distinct = (values: string[]) => [...new Set(values)].sort((a, b) => a.localeCompare(b));

function FilterBar({ filters, organisations, children }: { filters: Filters; organisations?: string[]; children?: ReactNode }) {
  return (
    <Group align="flex-end">
      <TextInput label="Search" type="search" value={filters.get('q')} onChange={(e) => filters.set('q', e.currentTarget.value)} />
      {organisations && <Choice filters={filters} name="org" label="Organisation" all="All organisations" options={organisations.map((o) => ({ value: o, label: o }))} />}
      {children}
    </Group>
  );
}

function Choice({ filters, name, label, all, options }: { filters: Filters; name: string; label: string; all: string; options: { value: string; label: string }[] }) {
  return <NativeSelect label={label} value={filters.get(name)} onChange={(e) => filters.set(name, e.currentTarget.value)} data={[{ value: '', label: all }, ...options]} />;
}

function Figure({ label, value, to }: { label: string; value: number; to: string }) {
  return (
    <Card withBorder component={Link} to={to}>
      <Text size="sm" c="dimmed">{label}</Text>
      <Text size="xl" fw={700}>{number(value)}</Text>
    </Card>
  );
}

const days = (value: number | null) => (value === null ? '–' : `${value.toLocaleString(undefined, { maximumFractionDigits: 1 })} days`);

/** The key flow figures; the flow analytics page explains them. */
function FlowFigures() {
  const flow = useQuery({ queryKey: ['data', 'flow', {}], queryFn: () => unwrap(client.GET('/api/flow')) });
  if (!flow.data) return flow.error ? <ErrorMessage error={flow.error} retry={() => void flow.refetch()} /> : null;
  const r = flow.data.report;
  const coverage = r.cycleCoverage.share === null || r.cycleCoverage.share === undefined ? '' : `, from ${Math.round(r.cycleCoverage.share * 100)}% of items`;
  return (
    <>
      {r.unmapped > 0 && <Alert color="yellow">{plural(r.unmapped, 'item')} left out of the flow figures because a status has no meaning yet. <Link to="/flow">See flow analytics</Link></Alert>}
      <SimpleGrid cols={{ base: 2, md: 4 }}>
        <Card withBorder component={Link} to="/flow/items?metric=InProgress"><Text size="sm" c="dimmed">In progress</Text><Text size="xl" fw={700}>{number(r.inProgress)}</Text></Card>
        <Card withBorder component={Link} to="/flow/items?metric=Completed"><Text size="sm" c="dimmed">Completed, 12 weeks</Text><Text size="xl" fw={700}>{number(r.completed)}</Text></Card>
        <Card withBorder component={Link} to="/flow/items?metric=CycleTime"><Text size="sm" c="dimmed">Median cycle time</Text><Text size="xl" fw={700}>{days(r.cycleTime.median)}</Text><Text size="xs" c="dimmed">{r.cycleQuality === 'Incomplete' ? 'Incomplete' : ''}{coverage}</Text></Card>
        <Card withBorder component={Link} to="/flow/items?metric=Blocked"><Text size="sm" c="dimmed">Blocked</Text><Text size="xl" fw={700}>{number(r.blocked)}</Text></Card>
      </SimpleGrid>
    </>
  );
}

/** Active repositories by health band, each opening the list behind it. */
function HealthSummary() {
  const repositories = useRepositories();
  const health = useHealth();
  const left = useLeftOut();
  if (!repositories.data || !health.data) return null;
  const counted = new Set(repositories.data.filter((r) => !r.isArchived && r.role !== 'Fork' && !r.missingSince && !left.has(r.organisation)).map((r) => r.id));
  const scored = health.data.filter((h) => counted.has(h.repositoryId));
  const bands = (Object.keys(bandLabels) as HealthBand[]).map((band) => ({ band, repositories: scored.filter((h) => bandOf(h.score) === band).length }));
  const incomplete = scored.filter((h) => h.isIncomplete).length;
  return (
    <Card withBorder component="section" aria-labelledby="health-title">
      <Title order={2} size="h4" id="health-title">Health of active repositories</Title>
      <Text size="sm" c="dimmed" mb="sm">Recent commits, CI and project relationships, weighted by the kind of repository. Planning repositories get no score.{incomplete > 0 ? ` ${plural(incomplete, 'score is', 'scores are')} incomplete because some data is missing.` : ''}</Text>
      <Table>
        <Table.Thead><Table.Tr><Table.Th>Health</Table.Th><Table.Th ta="right">Repositories</Table.Th></Table.Tr></Table.Thead>
        <Table.Tbody>
          {bands.map((b) => (
            <Table.Tr key={b.band}>
              <Table.Td><BandLabel band={b.band} /></Table.Td>
              <Table.Td ta="right"><Anchor component={Link} to={`/repositories?scope=counted&health=${b.band}`}>{number(b.repositories)}</Anchor></Table.Td>
            </Table.Tr>
          ))}
        </Table.Tbody>
      </Table>
    </Card>
  );
}

export function PortfolioPage() {
  const query = useQuery({ queryKey: ['data', 'overview'], queryFn: () => unwrap(client.GET('/api/overview')) });
  return (
    <Page title="Portfolio" description="How work flows across your organisations over the last twelve weeks, what exists, and how the automated checks are doing.">
      <FlowFigures />
      <Loaded query={query}>
        {(o) => {
          const { organisations, forks, archived, missing } = o.notCounted;
          const left = [forks > 0 && plural(forks, 'fork'), archived > 0 && plural(archived, 'archived repository', 'archived repositories'),
            missing > 0 && plural(missing, 'repository', 'repositories') + ' no longer found on GitHub', organisations.length > 0 && `everything in ${organisations.join(', ')}`].filter(Boolean);
          return (
            <>
              <SimpleGrid cols={{ base: 2, md: 4 }}>
                <Figure label="Open projects" value={o.projects} to="/projects?scope=counted" />
                <Figure label="Active repositories" value={o.repositories} to="/repositories?scope=counted" />
                <Figure label="Open issues" value={o.openIssues} to="/repositories?scope=counted" />
                <Figure label="Open pull requests" value={o.openPullRequests} to="/repositories?scope=counted" />
              </SimpleGrid>
              {left.length > 0 && <Text size="sm" c="dimmed">Not counted: {left.join('; ')}.</Text>}
              <HealthSummary />
              <Card withBorder component="section" aria-labelledby="ci-title">
                <Title order={2} size="h4" id="ci-title">CI state of active repositories</Title>
                <Text size="sm" c="dimmed" mb="sm">The latest result on the default branch. One failing workflow makes the repository failing.</Text>
                <Table>
                  <Table.Thead><Table.Tr><Table.Th>State</Table.Th><Table.Th ta="right">Repositories</Table.Th></Table.Tr></Table.Thead>
                  <Table.Tbody>
                    {o.ci.map((c) => (
                      <Table.Tr key={c.state}>
                        <Table.Td><CiLabel state={c.state} /></Table.Td>
                        <Table.Td ta="right"><Anchor component={Link} to={`/repositories?scope=counted&ci=${c.state}`}>{number(c.repositories)}</Anchor></Table.Td>
                      </Table.Tr>
                    ))}
                  </Table.Tbody>
                </Table>
              </Card>
            </>
          );
        }}
      </Loaded>
    </Page>
  );
}

const PrivateLabel = () => <Badge size="sm" variant="outline" color="gray">Private</Badge>;
const MissingLabel = ({ since }: { since: string }) => <Badge size="sm" color="yellow" variant="light">Not found since {formatDate(since)}</Badge>;
const External = ({ href, children }: { href: string; children: ReactNode }) => <Anchor href={href} target="_blank" rel="noreferrer">{children}</Anchor>;

/** Organisations that an administrator left out of portfolio totals. */
function useLeftOut() {
  const organisations = useQuery({ queryKey: ['organisations'], queryFn: () => unwrap(client.GET('/api/organisations')) });
  return new Set(organisations.data?.filter((o) => !o.countsInTotals).map((o) => o.login));
}

const countedScope = [{ value: 'counted', label: 'Only what counts in totals' }];

export function ProjectsPage() {
  const query = useProjects();
  const filters = useFilters();
  const left = useLeftOut();
  return (
    <Page title="Projects" description="GitHub project boards with the number of cards in each status, including archived cards. The largest boards come first.">
      <Loaded query={query}>
        {(all) => {
          if (all.length === 0) return <Empty icon={IconFolders} title="No projects found">The connected organisations have no projects you may see.</Empty>;
          // The same rule as the open projects on the Portfolio page.
          const counted = (p: (typeof all)[number]) => !p.isClosed && !p.missingSince && !left.has(p.organisation);
          const list = all.filter((p) => contains(filters.get('q'), p.title, p.description, ...p.statuses.map((s) => s.name))
            && (!filters.get('org') || p.organisation === filters.get('org')) && (!filters.get('state') || p.isClosed === (filters.get('state') === 'closed'))
            && (!filters.get('scope') || counted(p)))
            .sort((a, b) => b.items - a.items || a.title.localeCompare(b.title));
          return (
            <>
              <FilterBar filters={filters} organisations={distinct(all.map((p) => p.organisation))}>
                <Choice filters={filters} name="state" label="State" all="Open and closed" options={[{ value: 'open', label: 'Open' }, { value: 'closed', label: 'Closed' }]} />
                <Choice filters={filters} name="scope" label="Show" all="Everything" options={countedScope} />
              </FilterBar>
              <Text size="sm" role="status">{list.length} of {plural(all.length, 'project')}</Text>
              <Table.ScrollContainer minWidth={720}>
                <Table verticalSpacing="sm">
                  <Table.Thead><Table.Tr><Table.Th>Project</Table.Th><Table.Th>Cards by status</Table.Th><Table.Th ta="right">Cards</Table.Th><Table.Th ta="right">Repositories</Table.Th><Table.Th>Last change</Table.Th></Table.Tr></Table.Thead>
                  <Table.Tbody>
                    {list.map((p) => (
                      <Table.Tr key={p.id}>
                        <Table.Td>
                          <External href={p.url}>{p.title}</External>
                          <Group gap={6}><Text size="xs" c="dimmed">{p.organisation} #{p.number}</Text>{p.isPrivate && <PrivateLabel />}{p.isClosed && <Badge size="sm" variant="light" color="gray">Closed</Badge>}{p.missingSince && <MissingLabel since={p.missingSince} />}</Group>
                        </Table.Td>
                        <Table.Td>
                          <Text size="sm">
                            {p.statuses.map((s) => `${s.name}${s.isCurrent ? '' : ' (removed)'} ${number(s.items)}`).join(' · ')}
                            {p.withoutStatus > 0 && `${p.statuses.length ? ' · ' : ''}No status ${number(p.withoutStatus)}`}
                          </Text>
                        </Table.Td>
                        <Table.Td ta="right">{number(p.items)}<Text size="xs" c="dimmed">{number(p.archivedItems)} archived</Text></Table.Td>
                        <Table.Td ta="right"><Anchor component={Link} to={`/relationships?project=${p.id}&state=Confirmed`}>{number(p.repositories)}</Anchor></Table.Td>
                        <Table.Td>{formatDate(p.updatedAt)}</Table.Td>
                      </Table.Tr>
                    ))}
                  </Table.Tbody>
                </Table>
              </Table.ScrollContainer>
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
    <Page title="Repositories" description="Health, activity, releases and CI state. Every health score opens into its calculation. Commits by bots, such as Renovate, do not count as activity by people.">
      <Loaded query={query}>
        {(all) => {
          if (all.length === 0) return <Empty icon={IconGitFork} title="No repositories found">The connected organisations have no repositories you may see.</Empty>;
          const counted = (r: Repository) => !r.isArchived && r.role !== 'Fork' && !r.missingSince && !left.has(r.organisation);
          const list = all.filter((r) => contains(filters.get('q'), r.name, r.description, r.language) && (!filters.get('org') || r.organisation === filters.get('org'))
            && (!filters.get('ci') || r.ci === filters.get('ci')) && (!filters.get('scope') || counted(r))
            && (!filters.get('health') || bandOf(scores.get(r.id)?.score ?? null) === filters.get('health')));
          return (
            <>
              <FilterBar filters={filters} organisations={distinct(all.map((r) => r.organisation))}>
                <Choice filters={filters} name="health" label="Health" all="All scores" options={Object.entries(bandLabels).map(([value, [label]]) => ({ value, label }))} />
                <Choice filters={filters} name="ci" label="CI state" all="All states" options={Object.entries(ciLabels).map(([value, [label]]) => ({ value, label }))} />
                <Choice filters={filters} name="scope" label="Show" all="Everything" options={countedScope} />
              </FilterBar>
              <Text size="sm" role="status">{list.length} of {plural(all.length, 'repository', 'repositories')}</Text>
              <Table.ScrollContainer minWidth={980}>
                <Table verticalSpacing="sm">
                  <Table.Thead><Table.Tr>
                    <Table.Th>Repository</Table.Th><Table.Th>Health</Table.Th><Table.Th>CI</Table.Th><Table.Th>Last commit by a person</Table.Th><Table.Th>Latest release</Table.Th>
                    <Table.Th ta="right">Open issues</Table.Th><Table.Th ta="right">Open pull requests</Table.Th><Table.Th ta="right">Projects</Table.Th>
                  </Table.Tr></Table.Thead>
                  <Table.Tbody>
                    {list.map((r) => (
                      <Table.Tr key={r.id}>
                        <Table.Td>
                          <External href={r.url}>{r.name}</External>
                          <Group gap={6}>
                            <Text size="xs" c="dimmed">{[r.organisation, r.language].filter(Boolean).join(' · ')}</Text>
                            {r.role !== 'Code' && <Badge size="sm" variant="light" color="gray">{roleLabels[r.role]}</Badge>}
                            {r.isPrivate && <PrivateLabel />}{r.isArchived && <Badge size="sm" variant="light" color="gray">Archived</Badge>}{r.missingSince && <MissingLabel since={r.missingSince} />}
                          </Group>
                        </Table.Td>
                        <Table.Td><HealthCell repository={r} health={scores.get(r.id)} canEdit={canEdit} /></Table.Td>
                        <Table.Td>{r.ci ? <CiLabel state={r.ci} /> : <Text size="sm" c="dimmed">Not read</Text>}</Table.Td>
                        <Table.Td>{r.lastHumanCommitAt ? formatDate(r.lastHumanCommitAt) : r.lastCommitAt ? <>Only bots recently<Text size="xs" c="dimmed">last: {formatDate(r.lastCommitAt)}</Text></> : 'No commits'}</Table.Td>
                        <Table.Td>{r.latestReleaseAt ? <>{r.latestRelease}<Text size="xs" c="dimmed">{formatDate(r.latestReleaseAt)}</Text></> : r.latestTag ? <>None<Text size="xs" c="dimmed">latest tag: {r.latestTag}</Text></> : 'None'}</Table.Td>
                        <Table.Td ta="right">{number(r.openIssues)}</Table.Td>
                        <Table.Td ta="right">{number(r.openPullRequests)}</Table.Td>
                        <Table.Td ta="right">{r.projects > 0 ? <Anchor component={Link} to={`/relationships?repository=${r.id}`}>{number(r.projects)}</Anchor> : 0}</Table.Td>
                      </Table.Tr>
                    ))}
                  </Table.Tbody>
                </Table>
              </Table.ScrollContainer>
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
    <Page title="Relationships" description="Which repositories belong to which projects. References between issues only suggest a relationship; a person confirms it.">
      {decide.error && <ErrorMessage error={decide.error} />}
      <Loaded query={query}>
        {(all) => {
          const list = all.filter((r) => contains(filters.get('q'), r.projectTitle, r.repositoryName) && (!filters.get('state') || r.state === filters.get('state'))
            && (!projectId || r.projectId === projectId) && (!repositoryId || r.repositoryId === repositoryId));
          const canAdd = canEdit && projectId > 0 && repositoryId > 0 && !all.some((r) => r.projectId === projectId && r.repositoryId === repositoryId);
          return (
            <>
              <FilterBar filters={filters}>
                <Choice filters={filters} name="state" label="State" all="All states" options={['Confirmed', 'Inferred', 'Rejected'].map((s) => ({ value: s, label: s }))} />
                <Choice filters={filters} name="project" label="Project" all="All projects" options={(projects.data ?? []).map((p) => ({ value: String(p.id), label: `${p.title} (${p.organisation} #${p.number})` }))} />
                <Choice filters={filters} name="repository" label="Repository" all="All repositories" options={(repositories.data ?? []).map((r) => ({ value: String(r.id), label: `${r.organisation}/${r.name}` }))} />
                {canAdd && <Button loading={decide.isPending} onClick={() => decide.mutate({ projectId, repositoryId, decision: 'Added' })}>Add this relationship</Button>}
              </FilterBar>
              {canEdit && <Text size="sm" c="dimmed">To add a relationship, choose a project and a repository that are not related yet.</Text>}
              {all.length === 0
                ? <Empty icon={IconTopologyStar3} title="No relationships found">They appear when boards contain issues from repositories, or when repositories are linked to a project.</Empty>
                : <>
                    <Text size="sm" role="status">{list.length} of {plural(all.length, 'relationship')}</Text>
                    <Table.ScrollContainer minWidth={680}>
                      <Table verticalSpacing="sm">
                        <Table.Thead><Table.Tr><Table.Th>Project</Table.Th><Table.Th>Repository</Table.Th><Table.Th>State</Table.Th><Table.Th>Why</Table.Th>{canEdit && <Table.Th>Decision</Table.Th>}</Table.Tr></Table.Thead>
                        <Table.Tbody>
                          {list.map((r) => {
                            const change = (decision: Relationship['decision']) => decide.mutate({ projectId: r.projectId, repositoryId: r.repositoryId, decision });
                            const name = `${r.projectTitle} and ${r.repositoryName}`;
                            return (
                              <Table.Tr key={`${r.projectId}-${r.repositoryId}`}>
                                <Table.Td>{r.projectTitle}</Table.Td>
                                <Table.Td>{r.repositoryName}</Table.Td>
                                <Table.Td><Badge variant="light" color={stateColors[r.state]} miw="max-content">{r.state}</Badge></Table.Td>
                                <Table.Td>{evidence(r)}{r.hasConflict && <Text size="xs" c="var(--state-warning)">Rejected here, but GitHub still shows it</Text>}</Table.Td>
                                {canEdit && <Table.Td>
                                  <Group gap="xs" wrap="nowrap">
                                    {r.decision === 'None'
                                      ? <>
                                          {r.state === 'Inferred' && <Button size="compact-sm" variant="light" aria-label={`Confirm ${name}`} onClick={() => change('Confirmed')}>Confirm</Button>}
                                          <Button size="compact-sm" variant="default" aria-label={`Reject ${name}`} onClick={() => change('Rejected')}>Reject</Button>
                                        </>
                                      : <Button size="compact-sm" variant="default" aria-label={`Undo the decision on ${name}`} onClick={() => change('None')}>Undo</Button>}
                                  </Group>
                                </Table.Td>}
                              </Table.Tr>
                            );
                          })}
                        </Table.Tbody>
                      </Table>
                    </Table.ScrollContainer>
                  </>}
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
    ['Private data', (r) => (r.includesPrivate ? 'Included' : 'Not visible to you')],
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

import { Anchor, Badge, Card, Group, SimpleGrid, Stack, Table, Text, Title } from '@mantine/core';
import { IconBrandGithub, IconFolders, IconGitFork, IconListDetails } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { Link, useParams } from 'react-router';
import { client, unwrap, useProjects, useRelationships, useRepositories } from '../api';
import { CiLabel, Empty, Loaded, Page, formatDate, number, plural } from '../ui';
import { CategoryLabel, Figure, days, leftOutLabels, percent, qualityLabels } from './FlowPages';
import { Calculation, useHealth } from './HealthPages';

const GitHubLink = ({ href }: { href: string }) => (
  <Anchor href={href} target="_blank" rel="noreferrer"><Group gap={4} wrap="nowrap"><IconBrandGithub size={16} aria-hidden />Open on GitHub</Group></Anchor>
);

function Section({ id, title, children }: { id: string; title: string; children: ReactNode }) {
  return (
    <Card withBorder component="section" aria-labelledby={id}>
      <Title order={2} size="h4" id={id} mb="xs">{title}</Title>
      {children}
    </Card>
  );
}

const duration = (from: string | null, until: string | null) => {
  if (!from) return '–';
  const ms = (until ? new Date(until) : new Date()).getTime() - new Date(from).getTime();
  return days(Math.max(0, ms / 86_400_000));
};

export function ProjectPage() {
  const id = Number(useParams().id);
  const projects = useProjects();
  const relationships = useRelationships();
  const flow = useQuery({ queryKey: ['data', 'flow', { project: id }], queryFn: () => unwrap(client.GET('/api/flow', { params: { query: { project: id } } })) });
  const inProgress = useQuery({ queryKey: ['data', 'flow-items', 'InProgress', { project: id }],
    queryFn: () => unwrap(client.GET('/api/flow/items', { params: { query: { metric: 'InProgress', project: id } } })) });
  const project = projects.data?.find((p) => p.id === id);
  const repositories = (relationships.data ?? []).filter((r) => r.projectId === id && r.state === 'Confirmed');
  if (projects.data && !project) return <Page title="Project"><Empty icon={IconFolders} title="Project not found">It does not exist, or you may not see it.</Empty></Page>;
  const items = (metric: string) => `/flow/items?metric=${metric}&project=${id}`;
  return (
    <Page title={project?.title ?? 'Project'} description={project ? `${project.organisation} · ${plural(project.items, 'card')}${project.isClosed ? ' · closed' : ''}` : undefined}>
      {project && <Group><GitHubLink href={project.url} /><Anchor component={Link} to={`/flow?project=${id}`}>Flow analytics for this board</Anchor></Group>}
      <Loaded query={flow}>
        {({ report: r, from, to }) => (
          <Stack gap="xs">
            <Text size="sm" c="dimmed">{formatDate(from)} to {formatDate(to)}</Text>
            <SimpleGrid cols={{ base: 1, xs: 2, md: 4 }}>
              <Figure label="In progress" value={number(r.inProgress)} to={items('InProgress')} detail={r.age.median !== null ? `Median age ${days(r.age.median)}` : undefined} />
              <Figure label="Completed" value={number(r.completed)} to={items('Completed')} />
              <Figure label="Median cycle time" value={days(r.cycleTime.median)} to={items('CycleTime')} detail={`From ${percent(r.cycleCoverage.share)} of items · ${qualityLabels[r.cycleQuality]}`} />
              <Figure label="Blocked" value={number(r.blocked)} to={items('Blocked')} />
            </SimpleGrid>
          </Stack>
        )}
      </Loaded>
      <SimpleGrid cols={{ base: 1, md: 2 }}>
        <Section id="statuses-title" title="Cards by status">
          {project && (
            <Table>
              <Table.Thead><Table.Tr><Table.Th>Status</Table.Th><Table.Th ta="right">Cards</Table.Th></Table.Tr></Table.Thead>
              <Table.Tbody>{project.statuses.map((s) => <Table.Tr key={s.name}><Table.Td>{s.name}{!s.isCurrent && <Text size="xs" c="dimmed">No longer on the board</Text>}</Table.Td><Table.Td ta="right">{number(s.items)}</Table.Td></Table.Tr>)}</Table.Tbody>
            </Table>
          )}
        </Section>
        <Section id="repositories-title" title="Repositories">
          {repositories.length === 0 ? <Text size="sm">No confirmed repositories. <Anchor component={Link} to={`/relationships?project=${id}`}>See suggestions</Anchor></Text> : (
            <Stack gap={4}>{repositories.map((r) => <Anchor key={r.repositoryId} component={Link} to={`/repositories/${r.repositoryId}`}>{r.repositoryName}</Anchor>)}</Stack>
          )}
        </Section>
      </SimpleGrid>
      <Section id="wip-title" title="In progress, oldest first">
        <Loaded query={inProgress}>
          {(rows) => rows.length === 0 ? <Text size="sm">Nothing in progress.</Text> : (
            <Table>
              <Table.Thead><Table.Tr><Table.Th>Item</Table.Th><Table.Th>Status</Table.Th><Table.Th ta="right">Age</Table.Th></Table.Tr></Table.Thead>
              <Table.Tbody>{[...rows].sort((a, b) => (b.ageDays ?? 0) - (a.ageDays ?? 0)).slice(0, 15).map((i) => (
                <Table.Tr key={i.workItemId}>
                  <Table.Td><Anchor component={Link} to={`/items/${i.workItemId}`}>{i.title}</Anchor><Text size="xs" c="dimmed">{i.repository}</Text></Table.Td>
                  <Table.Td>{i.status}{i.isBlocked && <Badge ml={6} size="sm" color="red" variant="light">Blocked</Badge>}</Table.Td>
                  <Table.Td ta="right">{i.ageIsMinimum ? 'at least ' : ''}{days(i.ageDays)}</Table.Td>
                </Table.Tr>
              ))}</Table.Tbody>
            </Table>
          )}
        </Loaded>
      </Section>
    </Page>
  );
}

export function RepositoryPage({ canEdit }: { canEdit: boolean }) {
  const id = Number(useParams().id);
  const repositories = useRepositories();
  const health = useHealth();
  const relationships = useRelationships();
  const detail = useQuery({ queryKey: ['data', 'repository', id], queryFn: () => unwrap(client.GET('/api/repositories/{id}', { params: { path: { id } } })) });
  const repository = repositories.data?.find((r) => r.id === id);
  const score = health.data?.find((h) => h.repositoryId === id);
  const projects = (relationships.data ?? []).filter((r) => r.repositoryId === id && r.state === 'Confirmed');
  if (repositories.data && !repository) return <Page title="Repository"><Empty icon={IconGitFork} title="Repository not found">It does not exist, or you may not see it.</Empty></Page>;
  return (
    <Page title={repository?.name ?? 'Repository'} description={repository ? [repository.organisation, repository.language, repository.description].filter(Boolean).join(' · ') : undefined}>
      {repository && <Group><GitHubLink href={repository.url} /><Text size="sm">{plural(repository.openIssues, 'open issue')} · {plural(repository.openPullRequests, 'open pull request')}</Text></Group>}
      <SimpleGrid cols={{ base: 1, md: 2 }}>
        <Section id="health-title" title="Health">
          {repository && score ? <Calculation repository={repository} health={score} canEdit={canEdit} /> : <Text size="sm" c="dimmed">No health score.</Text>}
        </Section>
        <Stack>
          <Section id="projects-title" title="Projects">
            {projects.length === 0 ? <Text size="sm">Not part of a project you can see.</Text> : (
              <Stack gap={4}>{projects.map((p) => <Anchor key={p.projectId} component={Link} to={`/projects/${p.projectId}`}>{p.projectTitle}</Anchor>)}</Stack>
            )}
          </Section>
          <Section id="releases-title" title="Latest releases">
            <Loaded query={detail}>
              {(d) => d.releases.length === 0 ? <Text size="sm">No published releases{repository?.latestTag ? `; latest tag ${repository.latestTag}` : ''}.</Text> : (
                <Table>
                  <Table.Tbody>{d.releases.map((r) => (
                    <Table.Tr key={r.tag}><Table.Td><Anchor href={r.url} target="_blank" rel="noreferrer">{r.name || r.tag}</Anchor>{r.isPrerelease && <Badge ml={6} size="sm" variant="light" color="gray">Pre-release</Badge>}</Table.Td><Table.Td ta="right">{formatDate(r.publishedAt)}</Table.Td></Table.Tr>
                  ))}</Table.Tbody>
                </Table>
              )}
            </Loaded>
          </Section>
        </Stack>
      </SimpleGrid>
      <Section id="workflows-title" title="Workflows">
        <Loaded query={detail}>
          {(d) => d.workflows.length === 0 ? <Text size="sm">No workflows.</Text> : (
            <Table.ScrollContainer minWidth={640}>
              <Table>
                <Table.Thead><Table.Tr><Table.Th>Workflow</Table.Th><Table.Th>State</Table.Th><Table.Th>Latest runs on the default branch</Table.Th></Table.Tr></Table.Thead>
                <Table.Tbody>{d.workflows.map((w) => (
                  <Table.Tr key={w.url + w.name}>
                    <Table.Td><Anchor href={w.url} target="_blank" rel="noreferrer">{w.name}</Anchor>{w.isGitHubManaged && <Text size="xs" c="dimmed">Managed by GitHub: not counted</Text>}{!w.isActive && <Text size="xs" c="dimmed">Switched off</Text>}</Table.Td>
                    <Table.Td><CiLabel state={w.state} /></Table.Td>
                    <Table.Td>{w.runs.length === 0 ? '–' : <Stack gap={2}>{w.runs.map((r) => (
                      <Anchor key={r.url + r.startedAt} href={r.url} target="_blank" rel="noreferrer" size="sm">{formatDate(r.startedAt, true)}: {r.status === 'completed' ? (r.conclusion ?? 'no result') : r.status.replace('_', ' ')}</Anchor>
                    ))}</Stack>}</Table.Td>
                  </Table.Tr>
                ))}</Table.Tbody>
              </Table>
            </Table.ScrollContainer>
          )}
        </Loaded>
      </Section>
    </Page>
  );
}

const stateLabels = { Open: 'Open', Closed: 'Closed' } as const;

export function WorkItemPage() {
  const id = Number(useParams().id);
  const query = useQuery({ queryKey: ['data', 'work-item', id], queryFn: () => unwrap(client.GET('/api/work-items/{id}', { params: { path: { id } } })) });
  return (
    <Page title={query.data?.item.title ?? 'Work item'} description="The status history on every board you may see, and what each status means with the mapping as it is now.">
      <Loaded query={query}>
        {(w) => (
          <>
            <Group>
              {w.item.url && <GitHubLink href={w.item.url} />}
              <Text size="sm">{w.item.repository} · {stateLabels[w.state as keyof typeof stateLabels] ?? w.state} · created {formatDate(w.createdAt)}{w.closedAt ? ` · closed ${formatDate(w.closedAt)}` : ''}</Text>
              {w.labels.map((l) => <Badge key={l} variant="light" color="gray" size="sm">{l}</Badge>)}
            </Group>
            <SimpleGrid cols={{ base: 1, xs: 2, md: 4 }}>
              <Card withBorder><Text size="sm" c="dimmed">Status</Text><Text fw={700}>{w.item.status ?? '–'}</Text><Text size="xs" c="dimmed">{w.item.workType}</Text></Card>
              <Card withBorder><Text size="sm" c="dimmed">Cycle time</Text><Text fw={700}>{days(w.item.cycleDays)}</Text><Text size="xs" c="dimmed">{w.item.leftOut ? leftOutLabels[w.item.leftOut] : w.item.completedAt ? `Completed ${formatDate(w.item.completedAt)}` : ''}</Text></Card>
              <Card withBorder><Text size="sm" c="dimmed">Lead time</Text><Text fw={700}>{days(w.item.leadDays)}</Text></Card>
              <Card withBorder><Text size="sm" c="dimmed">Age in progress</Text><Text fw={700}>{w.item.ageDays === null ? '–' : `${w.item.ageIsMinimum ? 'at least ' : ''}${days(w.item.ageDays)}`}</Text>{w.item.isBlocked && <Badge size="sm" color="red" variant="light">Blocked</Badge>}</Card>
            </SimpleGrid>
            {w.cards.length === 0 && <Empty icon={IconListDetails} title="Not on a board you may see">This item has no history you may see.</Empty>}
            {w.cards.map((c) => (
              <Section key={c.projectId} id={`card-${c.projectId}`} title={c.projectTitle}>
                {!c.isOpen && <Text size="sm" c="dimmed" mb="xs">Archived card or closed board: it does not hold back completion.</Text>}
                <Anchor component={Link} to={`/projects/${c.projectId}`} size="sm">Open the project</Anchor>
                <Table mt="xs">
                  <Table.Thead><Table.Tr><Table.Th>Status</Table.Th><Table.Th>Means</Table.Th><Table.Th>From</Table.Th><Table.Th>Until</Table.Th><Table.Th ta="right">Duration</Table.Th></Table.Tr></Table.Thead>
                  <Table.Tbody>{c.periods.map((p, i) => (
                    <Table.Tr key={i}>
                      <Table.Td>{p.status ?? 'No status'}</Table.Td>
                      <Table.Td>{p.status ? <CategoryLabel mapping={{ category: p.category, activity: p.activity }} /> : '–'}</Table.Td>
                      <Table.Td>{p.startedAt ? formatDate(p.startedAt, true) : '–'}{!p.startIsKnown && <Text size="xs" c="dimmed">First seen then; may have started earlier</Text>}{p.quality === 'Observed' && <Text size="xs" c="dimmed">Observed between syncs</Text>}</Table.Td>
                      <Table.Td>{p.endedAt ? formatDate(p.endedAt, true) : 'Now'}</Table.Td>
                      <Table.Td ta="right">{duration(p.startedAt, p.endedAt)}</Table.Td>
                    </Table.Tr>
                  ))}</Table.Tbody>
                </Table>
              </Section>
            ))}
          </>
        )}
      </Loaded>
    </Page>
  );
}

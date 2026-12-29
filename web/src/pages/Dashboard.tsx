import { ActionIcon, Alert, Anchor, Button, Card, Group, SimpleGrid, Stack, Table, Text, Title } from '@mantine/core';
import { IconAlertTriangle, IconArrowDown, IconArrowUp, IconCircleCheck, IconClockHour4, IconEye, IconEyeOff, IconLayoutDashboard, IconQuestionMark, IconCircleX, type Icon } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import { useState, type ReactNode } from 'react';
import { Link } from 'react-router';
import { client, unwrap, useChange, useRelationships, useRepositories, type Repository } from '../api';
import { CiLabel, ErrorMessage, Loaded, Page, number, plural } from '../ui';
import { ViewsMenu } from '../views';
import { ChangesWidget } from './ChangesPage';
import { FlowFilterBar, Figure, WeekChart, days, percent, qualityLabels, undatedText, useFlowFilters } from './FlowPages';
import { BandLabel, bandLabels, bandOf, useHealth, type HealthBand } from './HealthPages';

type FlowView = Awaited<ReturnType<typeof loadFlow>>;
type Filters = ReturnType<typeof useFlowFilters>;
const loadFlow = (query: Filters['query']) => unwrap(client.GET('/api/flow', { params: { query } }));

/** The widgets of the portfolio page, in their standard order. A personal layout can change the order and hide some. */
const widgets: { key: string; title: string }[] = [
  { key: 'attention', title: 'Needs attention' },
  { key: 'changes', title: 'What changed last week' },
  { key: 'figures', title: 'Key figures' },
  { key: 'throughput', title: 'Completed per week' },
  { key: 'wip', title: 'Work in progress over time' },
  { key: 'cycle', title: 'Cycle time trend' },
  { key: 'types', title: 'Completed work by type' },
  { key: 'health', title: 'Repository health' },
  { key: 'ci', title: 'CI state' },
];

type Placement = { key: string; hidden: boolean };

/** The stored order, with widgets it does not name at the end, so new widgets appear by themselves. */
function arrange(stored: Placement[]): Placement[] {
  const known = stored.filter((p) => widgets.some((w) => w.key === p.key));
  return [...known, ...widgets.filter((w) => !known.some((p) => p.key === w.key)).map((w) => ({ key: w.key, hidden: false }))];
}

function trend(now: number | null | undefined, before: number | null | undefined, unit: (n: number) => string, previous: string) {
  if (now === null || now === undefined || before === null || before === undefined) return `No comparison with ${previous}`;
  const change = now - before;
  if (Math.abs(change) < 0.05) return `Same as ${previous}`;
  return `${change > 0 ? 'Up' : 'Down'} ${unit(Math.abs(change))} from ${previous}`;
}

/** Repositories that belong to the selection: the organisation, or the confirmed repositories of the project. */
function useSelectedRepositories(filters: Filters) {
  const repositories = useRepositories();
  const relationships = useRelationships();
  const organisations = useQuery({ queryKey: ['organisations'], queryFn: () => unwrap(client.GET('/api/organisations')) });
  const login = organisations.data?.find((o) => o.id === filters.query.organisation)?.login;
  const ofProject = filters.query.project ? new Set((relationships.data ?? []).filter((r) => r.projectId === filters.query.project && r.state === 'Confirmed').map((r) => r.repositoryId)) : null;
  const left = new Set(organisations.data?.filter((o) => !o.countsInTotals).map((o) => o.login));
  const active = (r: Repository) => !r.isArchived && r.role !== 'Fork' && !r.missingSince && !left.has(r.organisation);
  return repositories.data?.filter((r) => active(r) && (!login || r.organisation === login) && (!ofProject || ofProject.has(r.id)));
}

export function PortfolioPage() {
  const filters = useFlowFilters();
  const flow = useQuery({ queryKey: ['data', 'flow', filters.query], queryFn: () => loadFlow(filters.query) });
  const layout = useQuery({ queryKey: ['layout'], queryFn: () => unwrap(client.GET('/api/layout')) });
  const [editing, setEditing] = useState<Placement[] | null>(null);
  const save = useChange((value: Placement[]) => unwrap(client.PUT('/api/layout', { body: { widgets: value } })), 'layout');
  const placements = editing ?? arrange(layout.data?.widgets ?? []);
  const move = (index: number, by: number) => setEditing((old) => {
    const next = [...(old ?? placements)];
    const item = next.splice(index, 1)[0]!;
    next.splice(index + by, 0, item);
    return next;
  });
  const toggle = (key: string) => setEditing((old) => (old ?? placements).map((p) => (p.key === key ? { ...p, hidden: !p.hidden } : p)));
  const repositories = useSelectedRepositories(filters);

  return (
    <Page title="Portfolio" description="Where to look today, how work flows, and how the repositories are doing. Every figure opens the items behind it."
      actions={<>
        <ViewsMenu />
        {!editing && <Button variant="default" leftSection={<IconLayoutDashboard size={16} aria-hidden />} onClick={() => setEditing(placements)}>Arrange</Button>}
      </>}>
      <FlowFilterBar filters={filters} />
      {editing && (
        <Alert color="blue" title="Arrange your page">
          <Stack gap="xs">
            <Text size="sm">Move widgets up or down, or hide them. Only you see this layout.</Text>
            {save.error && <ErrorMessage error={save.error} />}
            <Group>
              <Button loading={save.isPending} onClick={() => save.mutate(editing, { onSuccess: () => setEditing(null) })}>Save layout</Button>
              <Button variant="default" onClick={() => setEditing(null)}>Cancel</Button>
              <Button variant="subtle" onClick={() => save.mutate([], { onSuccess: () => setEditing(null) })}>Restore the standard layout</Button>
            </Group>
          </Stack>
        </Alert>
      )}
      <Loaded query={flow}>
        {(view) => (
          <Stack gap="lg">
            {placements.map((p, index) => {
              const title = widgets.find((w) => w.key === p.key)!.title;
              if (!editing) return p.hidden ? null : <div key={p.key}>{widget(p.key, view, filters, repositories)}</div>;
              return (
                <Card key={p.key} withBorder>
                  <Group justify="space-between">
                    <Text fw={600} c={p.hidden ? 'dimmed' : undefined}>{title}{p.hidden ? ' (hidden)' : ''}</Text>
                    <Group gap={4}>
                      <ActionIcon variant="default" aria-label={`Move ${title} up`} disabled={index === 0} onClick={() => move(index, -1)}><IconArrowUp size={16} aria-hidden /></ActionIcon>
                      <ActionIcon variant="default" aria-label={`Move ${title} down`} disabled={index === placements.length - 1} onClick={() => move(index, 1)}><IconArrowDown size={16} aria-hidden /></ActionIcon>
                      <ActionIcon variant="default" aria-label={`${p.hidden ? 'Show' : 'Hide'} ${title}`} onClick={() => toggle(p.key)}>{p.hidden ? <IconEye size={16} aria-hidden /> : <IconEyeOff size={16} aria-hidden />}</ActionIcon>
                    </Group>
                  </Group>
                </Card>
              );
            })}
          </Stack>
        )}
      </Loaded>
    </Page>
  );
}

function widget(key: string, view: FlowView, filters: Filters, repositories: Repository[] | undefined): ReactNode {
  const r = view.report;
  const items = (metric: string) => `/flow/items?metric=${metric}${filters.keep ? `&${filters.keep}` : ''}`;
  const previous = 'the period before';
  switch (key) {
    case 'attention': return <Attention view={view} items={items} repositories={repositories} />;
    case 'changes': return <ChangesWidget organisation={filters.query.organisation} project={filters.query.project} />;
    case 'figures': return (
      <>
      <SimpleGrid cols={{ base: 1, xs: 2, md: 4 }}>
        <Figure label="In progress" value={number(r.inProgress)} to={items('InProgress')} detail={r.age.median !== null ? `Median age ${days(r.age.median)}` : 'Open items in a WIP status'} />
        <Figure label="Completed" value={number(r.completed)} to={items('Completed')} detail={<>{trend(r.completed, view.previous.completed, (n) => plural(n, 'item'), previous)}{undatedText(r) && <><br />{undatedText(r)}</>}</>} />
        <Figure label="Median cycle time" value={days(r.cycleTime.median)} to={items('CycleTime')}
          detail={<>From {percent(r.cycleCoverage.share)} of items · {qualityLabels[r.cycleQuality]}<br />{trend(r.cycleTime.median, view.previous.medianCycleDays, days, previous)}</>} />
        <Figure label="Blocked" value={number(r.blocked)} to={items('Blocked')} detail={`${days(r.blockedDays)} blocked in total`} />
      </SimpleGrid>
      <Totals />
      </>
    );
    case 'throughput': return <WeekChart title="Completed per week" weeks={r.throughput} color="var(--chart-done)" unit="item" bulk />;
    case 'wip': return <WeekChart title="Work in progress at the end of each week" weeks={r.wipPerWeek} color="var(--chart-wip)" unit="item" />;
    case 'cycle': return <CycleTrend weeks={r.cycleTrend} />;
    case 'types': return (
      <Card withBorder component="section" aria-labelledby="types-title">
        <Title order={2} size="h4" id="types-title">Completed work by type</Title>
        {Object.keys(r.workTypes).length === 0 ? <Text size="sm" mt="xs">Nothing completed in this period.</Text> : (
          <Table mt="xs">
            <Table.Thead><Table.Tr><Table.Th>Type</Table.Th><Table.Th ta="right">Items</Table.Th><Table.Th ta="right">Share</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>{Object.entries(r.workTypes).map(([type, count]) => <Table.Tr key={type}><Table.Td>{type}</Table.Td><Table.Td ta="right">{number(count)}</Table.Td><Table.Td ta="right">{percent(count / r.completed)}</Table.Td></Table.Tr>)}</Table.Tbody>
          </Table>
        )}
      </Card>
    );
    case 'health': return <HealthWidget repositories={repositories} />;
    case 'ci': return <CiWidget repositories={repositories} />;
    default: return null;
  }
}

/** What exists in the whole portfolio, in a small line below the key figures. */
function Totals() {
  const overview = useQuery({ queryKey: ['data', 'overview'], queryFn: () => unwrap(client.GET('/api/overview')) });
  if (!overview.data) return null;
  const o = overview.data;
  const { organisations, forks, archived, missing } = o.notCounted;
  const left = [forks > 0 && plural(forks, 'fork'), archived > 0 && plural(archived, 'archived repository', 'archived repositories'),
    missing > 0 && plural(missing, 'repository', 'repositories') + ' no longer found on GitHub', organisations.length > 0 && `everything in ${organisations.join(', ')}`].filter(Boolean);
  return (
    <Text size="sm" c="dimmed" mt="sm">
      Whole portfolio: <Anchor component={Link} to="/projects?scope=counted" size="sm">{plural(o.projects, 'open project')}</Anchor>,{' '}
      <Anchor component={Link} to="/repositories?scope=counted" size="sm">{plural(o.repositories, 'active repository', 'active repositories')}</Anchor>,{' '}
      {plural(o.openIssues, 'open issue')} and {plural(o.openPullRequests, 'open pull request')}.{left.length > 0 ? ` Not counted: ${left.join('; ')}.` : ''}
    </Text>
  );
}

function Attention({ view, items, repositories }: { view: FlowView; items: (metric: string) => string; repositories: Repository[] | undefined }) {
  const health = useHealth();
  const r = view.report;
  const ids = new Set(repositories?.map((x) => x.id));
  const failing = repositories?.filter((x) => x.ci === 'Failing').length ?? 0;
  const poor = health.data?.filter((h) => ids.has(h.repositoryId) && bandOf(h.score) === 'Poor').length ?? 0;
  const signals: { icon: Icon; color: string; text: string; to: string }[] = [
    ...(r.ageing > 0 ? [{ icon: IconClockHour4, color: 'var(--state-warning)', text: `${plural(r.ageing, 'item')} in progress longer than 85% of completed work took (${days(r.ageingLimit)})`, to: items('Ageing') }] : []),
    ...(r.blocked > 0 ? [{ icon: IconCircleX, color: 'var(--state-critical)', text: `${plural(r.blocked, 'item')} blocked`, to: items('Blocked') }] : []),
    ...(failing > 0 ? [{ icon: IconCircleX, color: 'var(--state-critical)', text: `${plural(failing, 'repository', 'repositories')} with failing CI`, to: '/repositories?scope=counted&ci=Failing' }] : []),
    ...(poor > 0 ? [{ icon: IconAlertTriangle, color: 'var(--state-warning)', text: `${plural(poor, 'repository', 'repositories')} in poor health`, to: '/repositories?scope=counted&health=Poor' }] : []),
    ...(r.unmapped > 0 ? [{ icon: IconQuestionMark, color: 'var(--state-warning)', text: `${plural(r.unmapped, 'item')} left out because a status has no meaning yet`, to: items('Unmapped') }] : []),
  ];
  return (
    <Card withBorder component="section" aria-labelledby="attention-title">
      <Title order={2} size="h4" id="attention-title">Needs attention</Title>
      {signals.length === 0 ? <Group gap={6} mt="xs" c="var(--state-healthy)"><IconCircleCheck size={16} aria-hidden /><Text size="sm">Nothing needs attention in this selection.</Text></Group> : (
        <Stack gap={6} mt="xs">
          {signals.map((s) => (
            <Group key={s.text} gap={6} wrap="nowrap" c={s.color}><s.icon size={16} aria-hidden /><Anchor component={Link} to={s.to} size="sm">{s.text}</Anchor></Group>
          ))}
          {r.ageingLimit === null && r.inProgress > 0 && <Text size="xs" c="dimmed">Ageing work is shown once 20 items have been completed in the period.</Text>}
        </Stack>
      )}
    </Card>
  );
}

function HealthWidget({ repositories }: { repositories: Repository[] | undefined }) {
  const health = useHealth();
  if (!repositories || !health.data) return health.error ? <ErrorMessage error={health.error} retry={() => void health.refetch()} /> : null;
  const ids = new Set(repositories.filter((x) => x.role !== 'Planning').map((x) => x.id));
  const scored = health.data.filter((h) => ids.has(h.repositoryId));
  const bands = (Object.keys(bandLabels) as HealthBand[]).map((band) => ({ band, count: scored.filter((h) => bandOf(h.score) === band).length }));
  const incomplete = scored.filter((h) => h.isIncomplete).length;
  return (
    <Card withBorder component="section" aria-labelledby="health-title">
      <Title order={2} size="h4" id="health-title">Health of active repositories</Title>
      <Text size="sm" c="dimmed" mb="sm">Recent commits by people, CI and project relationships, weighted by the kind of repository. Planning repositories are left out.{incomplete > 0 ? ` ${plural(incomplete, 'score is', 'scores are')} incomplete because some data is missing.` : ''}</Text>
      <Table>
        <Table.Thead><Table.Tr><Table.Th>Health</Table.Th><Table.Th ta="right">Repositories</Table.Th></Table.Tr></Table.Thead>
        <Table.Tbody>{bands.map((b) => <Table.Tr key={b.band}><Table.Td><BandLabel band={b.band} /></Table.Td><Table.Td ta="right"><Anchor component={Link} to={`/repositories?scope=counted&health=${b.band}`}>{number(b.count)}</Anchor></Table.Td></Table.Tr>)}</Table.Tbody>
      </Table>
    </Card>
  );
}

function CiWidget({ repositories }: { repositories: Repository[] | undefined }) {
  if (!repositories) return null;
  const tally = new Map<NonNullable<Repository['ci']>, number>();
  for (const x of repositories) if (x.ci) tally.set(x.ci, (tally.get(x.ci) ?? 0) + 1);
  const counts = [...tally].map(([state, count]) => ({ state, count })).sort((a, b) => b.count - a.count);
  return (
    <Card withBorder component="section" aria-labelledby="ci-title">
      <Title order={2} size="h4" id="ci-title">CI state of active repositories</Title>
      <Text size="sm" c="dimmed" mb="sm">The latest result on the default branch. One failing workflow makes the repository failing.</Text>
      <Table>
        <Table.Thead><Table.Tr><Table.Th>State</Table.Th><Table.Th ta="right">Repositories</Table.Th></Table.Tr></Table.Thead>
        <Table.Tbody>{counts.map((c) => <Table.Tr key={c.state}><Table.Td><CiLabel state={c.state} /></Table.Td><Table.Td ta="right"><Anchor component={Link} to={`/repositories?scope=counted&ci=${c.state}`}>{number(c.count)}</Anchor></Table.Td></Table.Tr>)}</Table.Tbody>
      </Table>
    </Card>
  );
}

type WeekValue = FlowView['report']['cycleTrend'][number];

/** Median cycle time per week as a line with points; weeks with fewer than five items leave a gap. One series, so no legend. */
function CycleTrend({ weeks }: { weeks: WeekValue[] }) {
  const [shown, setShown] = useState<WeekValue | null>(null);
  const width = 640, height = 160, pad = 8;
  const max = Math.max(1, ...weeks.map((w) => w.median ?? 0));
  const x = (i: number) => (weeks.length <= 1 ? width / 2 : pad + (i * (width - 2 * pad)) / (weeks.length - 1));
  const y = (v: number) => height - (v / max) * (height - 2 * pad);
  // Separate lines between gaps, so a missing week is never drawn as a slope.
  const segments: string[] = [];
  let current: string[] = [];
  weeks.forEach((w, i) => {
    if (w.median === null) { if (current.length) segments.push(current.join(' ')); current = []; return; }
    current.push(`${current.length ? 'L' : 'M'}${x(i)},${y(w.median)}`);
  });
  if (current.length) segments.push(current.join(' '));
  const labelEvery = Math.max(4, Math.ceil(weeks.length / 8));
  return (
    <Card withBorder component="section" aria-labelledby="cycle-trend-title">
      <Title order={2} size="h4" id="cycle-trend-title">Cycle time trend</Title>
      <Text size="sm" c="dimmed" mb="xs" aria-live="polite">{shown
        ? `Week of ${shown.week}: ${shown.median === null ? `${plural(shown.count, 'item')}, too few for a median` : `median ${days(shown.median)} from ${plural(shown.count, 'item')}`}`
        : 'Median days from first WIP to done, per week of completion. Point at a week for its value.'}</Text>
      <svg viewBox={`0 0 ${width} ${height + 18}`} width="100%" role="img" aria-label="Median cycle time per week" onMouseLeave={() => setShown(null)}>
        <line x1="0" x2={width} y1={height} y2={height} stroke="var(--mantine-color-default-border)" />
        {shown && <line x1={x(weeks.indexOf(shown))} x2={x(weeks.indexOf(shown))} y1={0} y2={height} stroke="var(--mantine-color-default-border)" />}
        {segments.map((d) => <path key={d} d={d} fill="none" stroke="var(--chart-wip)" strokeWidth={2} />)}
        {weeks.map((w, i) => (
          <g key={w.week} onMouseEnter={() => setShown(w)} onFocus={() => setShown(w)} tabIndex={0} aria-label={`Week of ${w.week}: ${w.median === null ? 'no median' : days(w.median)}`}>
            <rect x={x(i) - (width / Math.max(1, weeks.length)) / 2} y={0} width={width / Math.max(1, weeks.length)} height={height} fill="transparent" />
            {w.median !== null && <circle cx={x(i)} cy={y(w.median)} r={4} fill="var(--chart-wip)" stroke="var(--mantine-color-body)" strokeWidth={2} />}
            {(i === 0 || i === weeks.length - 1 || (i % labelEvery === 0 && weeks.length - 1 - i >= labelEvery / 2)) && <text x={x(i)} y={height + 14} textAnchor="middle" fontSize="11" fill="var(--mantine-color-dimmed)">{w.week.slice(5)}</text>}
          </g>
        ))}
      </svg>
      {segments.length === 0 && <Text size="sm">No week had five or more completed items with a known cycle time.</Text>}
      <details><summary><Text span size="sm">Show as table</Text></summary>
        <Table><Table.Thead><Table.Tr><Table.Th>Week of</Table.Th><Table.Th ta="right">Median</Table.Th><Table.Th ta="right">Items</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>{weeks.map((w) => <Table.Tr key={w.week}><Table.Td>{w.week}</Table.Td><Table.Td ta="right">{days(w.median)}</Table.Td><Table.Td ta="right">{number(w.count)}</Table.Td></Table.Tr>)}</Table.Tbody>
        </Table>
      </details>
    </Card>
  );
}

import { Alert, Anchor, Badge, Button, Card, Group, NativeSelect, SimpleGrid, Stack, Table, Text, TextInput, Title } from '@mantine/core';
import { IconChartLine, IconCircle, IconCircleCheck, IconCircleHalf2, IconCircleMinus, IconQuestionMark, IconSettings, type Icon } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import { useState, type ReactNode } from 'react';
import { Link, useSearchParams } from 'react-router';
import { client, unwrap, useChange, useProjects, type FlowActivity, type FlowItem, type FlowMetric, type LeftOut, type Mapping, type MetricQuality, type StatusCategory, type StatusRow, type WeekCount } from '../api';
import { Empty, ErrorMessage, Loaded, Page, formatDate, number, plural } from '../ui';
import { isoDate } from '../csv';
import { DataTable, moment, path, useTableState, type Column } from '../table';
import { ViewsMenu } from '../views';
import { HealthWeightsSection } from './HealthPages';

export const days = (value: number | null | undefined) => (value === null || value === undefined ? '–' : `${value.toLocaleString(undefined, { maximumFractionDigits: 1 })} days`);
export const percent = (share: number | null | undefined) => (share === null || share === undefined ? '–' : `${Math.round(share * 100)}%`);

export const categoryLabels: Record<StatusCategory, [label: string, icon: Icon, color: string]> = {
  ToDo: ['To do', IconCircle, 'var(--flow-todo)'],
  Wip: ['In progress', IconCircleHalf2, 'var(--flow-wip)'],
  Done: ['Done', IconCircleCheck, 'var(--flow-done)'],
  Excluded: ['Excluded', IconCircleMinus, 'var(--flow-todo)'],
};
const activityLabels: Record<FlowActivity, string> = { Active: 'active', Waiting: 'waiting', Blocked: 'blocked' };
export const qualityLabels: Record<MetricQuality, string> = {
  GitHubHistory: 'From GitHub history', Observed: 'Partly observed between syncs', Estimated: 'Estimated', Incomplete: 'Incomplete: coverage below 70%', Unavailable: 'No usable items',
};
export const leftOutLabels: Record<LeftOut, string> = {
  Unmapped: 'A status has no mapping', Excluded: 'Excluded', NeverInWip: 'Never in a WIP status', UnknownStart: 'Date of a move into or within WIP not known',
  UnknownCompletion: 'Completion date not known', UnreliableCreation: 'Creation date was imported', NoActivity: 'Part of the time has no activity', SeveralBoards: 'On several boards',
};

/** Items found done in the period that are not counted as completed, because GitHub gives no date. */
export const undatedText = (r: { completionUnknown: number }) => (r.completionUnknown > 0 ? `and ${number(r.completionUnknown)} found done, with no known date` : '');

export function CategoryLabel({ mapping }: { mapping: Mapping | null }) {
  if (!mapping?.category) return <Group gap={6} wrap="nowrap" c="var(--state-warning)"><IconQuestionMark size={16} aria-hidden /><Text size="sm" c="var(--state-warning)">Not mapped</Text></Group>;
  const [label, CategoryIcon, color] = categoryLabels[mapping.category];
  return <Group gap={6} wrap="nowrap" c={color}><CategoryIcon size={16} aria-hidden /><Text size="sm" c={color}>{label}{mapping.activity ? `, ${activityLabels[mapping.activity]}` : ''}{mapping.afterDevelopment === null || mapping.afterDevelopment === undefined ? '' : mapping.afterDevelopment ? ', after development' : ', still in development'}</Text></Group>;
}

/** Organisation, project and period come from the address, so a view can be shared. */
export function useFlowFilters() {
  const [params, setParams] = useSearchParams();
  const get = (name: string) => params.get(name) ?? '';
  const set = (name: string, value: string) => setParams((old) => {
    const next = new URLSearchParams(old);
    if (value) next.set(name, value); else next.delete(name);
    if (name === 'organisation') next.delete('project');
    return next;
  }, { replace: true });
  const query = { organisation: Number(get('organisation')) || undefined, project: Number(get('project')) || undefined, from: get('from') || undefined, to: get('to') || undefined };
  const keep = ['organisation', 'project', 'from', 'to'].filter((k) => get(k)).map((k) => `${k}=${encodeURIComponent(get(k))}`).join('&');
  return { get, set, query, keep };
}

/** Without a period, for a page that has its own. */
export function FlowFilterBar({ filters, period = true }: { filters: ReturnType<typeof useFlowFilters>; period?: boolean }) {
  const organisations = useQuery({ queryKey: ['organisations'], queryFn: () => unwrap(client.GET('/api/organisations')) });
  const projects = useProjects();
  const login = organisations.data?.find((o) => String(o.id) === filters.get('organisation'))?.login;
  const choices = (projects.data ?? []).filter((p) => !login || p.organisation === login).sort((a, b) => a.title.localeCompare(b.title));
  return (
    <Group align="flex-end">
      <NativeSelect label="Organisation" value={filters.get('organisation')} onChange={(e) => filters.set('organisation', e.currentTarget.value)}
        data={[{ value: '', label: 'All organisations' }, ...(organisations.data ?? []).map((o) => ({ value: String(o.id), label: o.login }))]} />
      <NativeSelect label="Project" value={filters.get('project')} onChange={(e) => filters.set('project', e.currentTarget.value)}
        data={[{ value: '', label: 'All projects' }, ...choices.map((p) => ({ value: String(p.id), label: p.title }))]} />
      {period && <TextInput label="From" type="date" value={filters.get('from')} onChange={(e) => filters.set('from', e.currentTarget.value)} />}
      {period && <TextInput label="To" type="date" value={filters.get('to')} onChange={(e) => filters.set('to', e.currentTarget.value)} />}
    </Group>
  );
}

export function Figure({ label, value, detail, to }: { label: string; value: string; detail?: ReactNode; to: string }) {
  return (
    <Card withBorder component={Link} to={to}>
      <Text size="sm" c="dimmed">{label}</Text>
      <Text size="xl" fw={700}>{value}</Text>
      {detail && <Text size="xs" c="dimmed" component="div">{detail}</Text>}
    </Card>
  );
}

/** Bars per week with a value on hover and a table for screen readers. One series, so no legend; bulk changes are hatched and named below. */
export function WeekChart({ title, weeks, color, unit, bulk }: { title: string; weeks: WeekCount[]; color: string; unit: string; bulk?: boolean }) {
  const [shown, setShown] = useState<WeekCount | null>(null);
  const max = Math.max(1, ...weeks.map((w) => w.count));
  // Many weeks get thinner bars without gaps, so the latest weeks stay inside the chart.
  const width = 640, height = 160, gap = weeks.length > 80 ? 0 : 2, bar = (width - gap * weeks.length) / Math.max(1, weeks.length);
  const labelEvery = Math.max(4, Math.ceil(weeks.length / 8));
  const id = title.replace(/\W/g, '');
  const hasBulk = bulk && weeks.some((w) => w.inBulk > 0);
  return (
    <Card withBorder component="section" aria-labelledby={`${id}-title`}>
      <Title order={2} size="h4" id={`${id}-title`}>{title}</Title>
      <Text size="sm" c="dimmed" mb="xs" aria-live="polite">{shown ? `Week of ${formatDate(shown.week)}: ${plural(shown.count, unit)}${shown.inBulk ? `, of which ${number(shown.inBulk)} in a bulk change` : ''}` : 'Point at a bar for its value.'}</Text>
      <svg viewBox={`0 0 ${width} ${height + 18}`} width="100%" role="img" aria-label={`${title}, per week`} onMouseLeave={() => setShown(null)}>
        <defs>
          <pattern id={`${id}-hatch`} width="6" height="6" patternUnits="userSpaceOnUse" patternTransform="rotate(45)">
            <rect width="6" height="6" fill={color} /><line x1="0" y1="0" x2="0" y2="6" stroke="var(--mantine-color-body)" strokeWidth="2" />
          </pattern>
        </defs>
        <line x1="0" x2={width} y1={height} y2={height} stroke="var(--mantine-color-default-border)" />
        {weeks.map((w, i) => {
          const x = i * (bar + gap), h = (w.count / max) * (height - 8), b = (w.inBulk / max) * (height - 8);
          return (
            <g key={w.week} onMouseEnter={() => setShown(w)} onFocus={() => setShown(w)} tabIndex={0} aria-label={`Week of ${w.week}: ${w.count}`}>
              <rect x={x} y={0} width={bar} height={height} fill="transparent" />
              {h > 0 && <rect x={x} y={height - h} width={bar} height={h - b} rx={bar > 6 ? 2 : 0} fill={color} />}
              {b > 0 && <rect x={x} y={height - b} width={bar} height={b} fill={`url(#${id}-hatch)`} />}
              {(i === 0 || i === weeks.length - 1 || (i % labelEvery === 0 && weeks.length - 1 - i >= labelEvery / 2)) && <text x={x + bar / 2} y={height + 14} textAnchor="middle" fontSize="11" fill="var(--mantine-color-dimmed)">{w.week.slice(5)}</text>}
            </g>
          );
        })}
      </svg>
      {hasBulk && <Text size="xs" c="dimmed">Hatched: completed in a bulk change, when many cards moved to one status at once. The dates are as recorded.</Text>}
      <details><summary><Text span size="sm">Show as table</Text></summary>
        <Table><Table.Thead><Table.Tr><Table.Th>Week of</Table.Th><Table.Th ta="right">{unit}s</Table.Th>{bulk && <Table.Th ta="right">In bulk change</Table.Th>}</Table.Tr></Table.Thead>
          <Table.Tbody>{weeks.map((w) => <Table.Tr key={w.week}><Table.Td>{formatDate(w.week)}</Table.Td><Table.Td ta="right">{number(w.count)}</Table.Td>{bulk && <Table.Td ta="right">{number(w.inBulk)}</Table.Td>}</Table.Tr>)}</Table.Tbody>
        </Table>
      </details>
    </Card>
  );
}

export function FlowPage({ canEdit }: { canEdit: boolean }) {
  const filters = useFlowFilters();
  const query = useQuery({ queryKey: ['data', 'flow', filters.query], queryFn: () => unwrap(client.GET('/api/flow', { params: { query: filters.query } })) });
  const items = (metric: FlowMetric) => `/flow/items?metric=${metric}${filters.keep ? `&${filters.keep}` : ''}`;
  return (
    <Page title="Flow analytics" actions={<ViewsMenu />} description="How work moves through the boards. Every figure opens the items behind it, including those left out and why. Teams are compared by their boards, never per person.">
      <FlowFilterBar filters={filters} />
      <Loaded query={query}>
        {({ report: r, from, to, isProjectLevel }) => (
          <>
            <Text size="sm" c="dimmed">{formatDate(from)} to {formatDate(to)}. {isProjectLevel ? 'This board on its own.' : 'Each issue counts once, also when it is on several boards; it is completed when it is done on every open board.'}</Text>
            {r.unmapped > 0 && (
              <Alert color="yellow" title={`${plural(r.unmapped, 'item')} left out: a status has no meaning yet`}>
                Statuses without a mapping: {Object.entries(r.unmappedStatuses).map(([name, count]) => `${name} (${number(count)})`).join(', ')}.{' '}
                <Anchor component={Link} to={items('Unmapped')}>See the items</Anchor>
                {canEdit && <>{' · '}<Anchor component={Link} to="/configuration">Map the statuses</Anchor></>}
              </Alert>
            )}
            <SimpleGrid cols={{ base: 1, xs: 2, md: 3 }}>
              <Figure label="Completed" value={number(r.completed)} to={items('Completed')} detail={undatedText(r) || 'Entered a done status and stayed there'} />
              <Figure label="Median cycle time" value={days(r.cycleTime.median)} to={items('CycleTime')}
                detail={<>{r.cycleTime.median === null && r.cycleTime.count > 0 ? `Fewer than 5 items: see the list. ` : ''}From {percent(r.cycleCoverage.share)} of items · {qualityLabels[r.cycleQuality]}{r.cycleTime.p85 !== null ? ` · 85%: ${days(r.cycleTime.p85)}` : ''}{r.cycleTime.average !== null ? ` · average ${days(r.cycleTime.average)}` : ''}</>} />
              <Figure label="In progress" value={number(r.inProgress)} to={items('InProgress')} detail={r.age.median !== null ? `Median age ${days(r.age.median)}` : 'Open items in a WIP status'} />
              <Figure label="Blocked" value={number(r.blocked)} to={items('Blocked')} detail={`${days(r.blockedDays)} blocked in total`} />
              <Figure label="Median lead time" value={days(r.leadTime.median)} to={items('LeadTime')} detail={`From creation · from ${percent(r.leadCoverage.share)} of items · ${qualityLabels[r.leadQuality]}`} />
              <Figure label="Flow efficiency" value={percent(r.flowEfficiency)} to={items('FlowEfficiency')} detail={`Estimated: a card in an active status does not prove someone works on it · from ${percent(r.efficiencyCoverage.share)} of items`} />
            </SimpleGrid>
            {r.completed === 0 && r.inProgress === 0 && r.unmapped === 0 && <Empty icon={IconChartLine} title="No flow in this selection">Choose a longer period, or another organisation or project.</Empty>}
            <SimpleGrid cols={{ base: 1, md: 2 }}>
              <WeekChart title="Completed per week" weeks={r.throughput} color="var(--chart-done)" unit="item" bulk />
              <WeekChart title="Work in progress at the end of each week" weeks={r.wipPerWeek} color="var(--chart-wip)" unit="item" />
            </SimpleGrid>
            <Card withBorder component="section" aria-labelledby="types-title">
              <Title order={2} size="h4" id="types-title">Completed work by type</Title>
              <Text size="sm" c="dimmed" mb="sm">From the GitHub issue type, then the rules under Configuration.</Text>
              {Object.keys(r.workTypes).length === 0 ? <Text size="sm">Nothing completed in this period.</Text> : (
                <Table>
                  <Table.Thead><Table.Tr><Table.Th>Type</Table.Th><Table.Th ta="right">Items</Table.Th><Table.Th ta="right">Share</Table.Th></Table.Tr></Table.Thead>
                  <Table.Tbody>{Object.entries(r.workTypes).map(([type, count]) => <Table.Tr key={type}><Table.Td>{type}</Table.Td><Table.Td ta="right">{number(count)}</Table.Td><Table.Td ta="right">{percent(count / r.completed)}</Table.Td></Table.Tr>)}</Table.Tbody>
                </Table>
              )}
            </Card>
          </>
        )}
      </Loaded>
    </Page>
  );
}

const metricTitles: Record<FlowMetric, string> = {
  Completed: 'Completed items', CycleTime: 'Cycle time', LeadTime: 'Lead time', InProgress: 'Items in progress', Blocked: 'Blocked items',
  Unmapped: 'Items with an unmapped status', Excluded: 'Excluded items', FlowEfficiency: 'Flow efficiency', Ageing: 'Ageing work',
};

const options = (values: (string | null)[]) => [...new Set(values)].filter((v) => v !== null).sort((a, b) => a.localeCompare(b)).map((value) => ({ value, label: value }));
const countsText = (i: FlowItem) => (i.leftOut ? `Left out: ${leftOutLabels[i.leftOut]}${i.unmappedStatuses.length > 0 ? ` (${i.unmappedStatuses.join(', ')})` : ''}`
  : `Yes${i.quality !== 'GitHubHistory' ? ` · ${i.quality === 'Observed' ? 'observed' : 'estimated'}` : ''}`);
export const itemColumns = (rows: FlowItem[]): Column<FlowItem>[] => [
  { key: 'item', label: 'Item', sort: (i) => i.title, filter: { type: 'text', text: (i) => [i.title, i.repository] }, cell: (i) => <><Anchor component={Link} to={`/items/${i.workItemId}`}>{i.title}</Anchor><Text size="xs" c="dimmed">{i.repository}</Text></> },
  { key: 'status', label: 'Status', sort: (i) => i.status, filter: { type: 'choice', values: (i) => [...(i.status ? [i.status] : []), ...(i.isBlocked ? ['blocked'] : [])], options: [...options(rows.map((i) => i.status)), ...(rows.some((i) => i.isBlocked) ? [{ value: 'blocked', label: 'Is blocked' }] : [])] }, cell: (i) => <>{i.status ?? '–'}{i.isBlocked && <Badge ml={6} size="sm" color="red" variant="light">Blocked</Badge>}</> },
  { key: 'type', label: 'Type', sort: (i) => i.workType, filter: { type: 'choice', values: (i) => [i.workType], options: options(rows.map((i) => i.workType)) }, cell: (i) => i.workType },
  { key: 'completed', label: 'Completed', sort: (i) => moment(i.completedAt), filter: { type: 'date', value: (i) => i.completedAt }, cell: (i) => <>{i.completedAt ? formatDate(i.completedAt) : '–'}{i.completedInBulk && <Text size="xs" c="dimmed">bulk change</Text>}</> },
  { key: 'cycle', label: 'Cycle', right: true, sort: (i) => i.cycleDays, filter: { type: 'number', value: (i) => i.cycleDays }, cell: (i) => days(i.cycleDays) },
  { key: 'lead', label: 'Lead', right: true, sort: (i) => i.leadDays, filter: { type: 'number', value: (i) => i.leadDays }, cell: (i) => days(i.leadDays) },
  { key: 'age', label: 'Age', right: true, sort: (i) => i.ageDays, filter: { type: 'number', value: (i) => i.ageDays }, cell: (i) => (i.ageDays === null ? '–' : `${i.ageIsMinimum ? 'at least ' : ''}${days(i.ageDays)}`) },
  { key: 'counts', label: 'Counts', sort: (i) => (i.leftOut ? leftOutLabels[i.leftOut] : null), filter: { type: 'choice', values: (i) => [i.leftOut ?? 'yes'], options: [{ value: 'yes', label: 'Yes' }, ...Object.entries(leftOutLabels).filter(([v]) => rows.some((i) => i.leftOut === v)).map(([value, label]) => ({ value, label }))] },
    cell: (i) => <Text size="sm" c={i.leftOut ? 'var(--state-warning)' : undefined}>{countsText(i)}</Text> },
];

export function FlowItemsPage() {
  const state = useTableState();
  const filters = useFlowFilters();
  const metric = (filters.get('metric') || 'Completed') as FlowMetric;
  const query = useQuery({ queryKey: ['data', 'flow-items', metric, filters.query], queryFn: () => unwrap(client.GET('/api/flow/items', { params: { query: { metric, ...filters.query } } })) });
  return (
    <Page title={metricTitles[metric] ?? 'Items'} description="The items behind the figure, with the same filters. Items that are left out are listed last, with the reason." actions={<ViewsMenu />}>
      <Anchor component={Link} to={`/flow${filters.keep ? `?${filters.keep}` : ''}`}>Back to flow analytics</Anchor>
      <Loaded query={query}>
        {(rows) => rows.length === 0 ? <Empty icon={IconChartLine} title="No items">Nothing matches this figure and these filters.</Empty> : (
          <>
            <TextInput label="Search" placeholder="In all details" type="search" maw={320} value={filters.get('q')} onChange={(e) => filters.set('q', e.currentTarget.value)} />
            <DataTable columns={itemColumns(rows)} rows={rows} rowKey={(i) => i.workItemId} state={state} minWidth={960} clears={['q']} count={{ total: rows.length, one: 'item' }}
              search={(i) => [i.title, i.repository, i.status, i.category && categoryLabels[i.category][0], i.workType, path(i.url), i.isBlocked ? 'Blocked' : null, i.completedInBulk ? 'bulk change' : null, countsText(i), ...i.labels, ...i.projects]}
              exported={{ name: `flow-${metric.toLowerCase()}`, columns: [
                ['Item', (i) => i.title], ['Repository', (i) => i.repository], ['Projects', (i) => i.projects.join('; ')], ['Labels', (i) => i.labels.join('; ')], ['Status', (i) => i.status], ['Blocked', (i) => i.isBlocked], ['Type', (i) => i.workType],
                ['Completed', (i) => isoDate(i.completedAt)], ['Bulk change', (i) => i.completedInBulk], ['Cycle days', (i) => i.cycleDays], ['Lead days', (i) => i.leadDays],
                ['Age days', (i) => i.ageDays], ['Age is a minimum', (i) => i.ageIsMinimum], ['Left out', (i) => (i.leftOut ? leftOutLabels[i.leftOut] : null)],
                ['Unmapped statuses', (i) => i.unmappedStatuses.join('; ')], ['Data quality', (i) => i.quality], ['Address', (i) => i.url],
              ] }} />
          </>
        )}
      </Loaded>
    </Page>
  );
}

type Choice = `${StatusCategory}|${FlowActivity | ''}${'' | '|yes' | '|no'}` | '' | 'reset';
const choices: { value: Choice; label: string }[] = [
  { value: '', label: 'No change' }, { value: 'ToDo|', label: 'To do' }, { value: 'Wip|Active', label: 'In progress, active' }, { value: 'Wip|Waiting', label: 'In progress, waiting' },
  { value: 'Wip|Blocked', label: 'In progress, blocked' },
  { value: 'Wip|Active|yes', label: 'After development, active' }, { value: 'Wip|Waiting|yes', label: 'After development, waiting' },
  { value: 'Wip|Active|no', label: 'Still in development, active' }, { value: 'Wip|Waiting|no', label: 'Still in development, waiting' }, { value: 'Done|', label: 'Done' }, { value: 'Excluded|', label: 'Excluded' },
];
const toChoice = (m: Mapping): Choice => `${m.category}|${m.activity ?? ''}` as Choice;
const fromChoice = (c: Choice) => (c === 'reset' ? { category: null, activity: null, afterDevelopment: null } : { category: c.split('|')[0] as StatusCategory, activity: (c.split('|')[1] || null) as FlowActivity | null, afterDevelopment: c.endsWith('|yes') ? true : c.endsWith('|no') ? false : null });

/** Status mapping and rules. The page address holds the level, so a link can point to one project's mapping. */
export function ConfigurationPage() {
  const [params, setParams] = useSearchParams();
  const state = useTableState();
  const level = params.get('level') ?? '';
  const [kind, id] = level.split(':');
  const organisationId = kind === 'organisation' ? Number(id) : undefined;
  const projectId = kind === 'project' ? Number(id) : undefined;
  const organisations = useQuery({ queryKey: ['organisations'], queryFn: () => unwrap(client.GET('/api/organisations')) });
  const projects = useProjects();
  const statuses = useQuery({ queryKey: ['data', 'statuses', level], queryFn: () => unwrap(client.GET('/api/statuses', { params: { query: { organisationId, projectId } } })) });
  const [changes, setChanges] = useState<Record<string, Choice>>({});
  const body = () => ({ organisationId: organisationId ?? null, projectId: projectId ?? null, changes: Object.entries(changes).filter(([, c]) => c).map(([statusKey, c]) => ({ statusKey, ...fromChoice(c) })) });
  const preview = useChange(() => unwrap(client.POST('/api/statuses/preview', { body: body() })));
  const save = useChange(() => unwrap(client.PUT('/api/statuses', { body: body() })), 'data');
  const pending = Object.values(changes).filter(Boolean).length;
  const choose = (key: string, value: Choice) => { setChanges((old) => ({ ...old, [key]: value })); preview.reset(); };
  const appliesNow = (s: StatusRow) => s.own ?? s.inherited;
  const meaning = (m: Mapping | null) => (m?.category ? `${categoryLabels[m.category][0]} ${m.activity ? activityLabels[m.activity] : ''}` : null);
  const statusColumns = (canEdit: boolean): Column<StatusRow>[] => [
    { key: 'status', label: 'Status', sort: (s) => s.names[0], cell: (s) => <>{s.names.join(' / ')}{!s.isOnBoard && <Text size="xs" c="dimmed">Only in history</Text>}</> },
    { key: 'cards', label: 'Cards now', right: true, sort: (s) => s.items, cell: (s) => number(s.items) },
    { key: 'applies', label: 'Applies now', sort: (s) => meaning(appliesNow(s)), cell: (s) => <><CategoryLabel mapping={appliesNow(s)} />{s.own ? <Text size="xs" c="dimmed">Set on this level</Text> : s.inheritedFrom && <Text size="xs" c="dimmed">From {s.inheritedFrom === 'Portfolio' ? 'all organisations' : 'the organisation'}</Text>}</> },
    { key: 'suggestion', label: 'Suggestion', sort: (s) => meaning(s.suggestion), cell: (s) => {
      const applies = appliesNow(s);
      return s.suggestion ? <Group gap="xs" wrap="nowrap"><CategoryLabel mapping={s.suggestion} />{canEdit && (!applies || !toChoice(applies).startsWith(toChoice(s.suggestion))) && <Button size="compact-xs" variant="default" onClick={() => choose(s.key, toChoice(s.suggestion!))}>Accept</Button>}</Group> : '–';
    } },
    ...(canEdit ? [{ key: 'change', label: 'Change', cell: (s: StatusRow) => (
      <NativeSelect aria-label={`Meaning of ${s.names[0]}`} size="xs" value={changes[s.key] ?? ''} onChange={(e) => choose(s.key, e.currentTarget.value as Choice)}
        data={[...choices, ...(s.own ? [{ value: 'reset' as Choice, label: 'Use the inherited mapping' }] : [])]} />
    ) }] : []),
  ];
  const levels = [{ value: '', label: 'All organisations (administrators)' }, ...(organisations.data ?? []).map((o) => ({ value: `organisation:${o.id}`, label: `Organisation: ${o.login}` })),
    ...(projects.data ?? []).map((p) => ({ value: `project:${p.id}`, label: `Project: ${p.title} (${p.organisation})` }))];
  return (
    <Page title="Configuration" description="What each board status means for the flow figures, and rules for work types and blocked work, and the weights of repository health. A project uses its own mapping, then its organisation's, then the one for all organisations. Suggestions have no effect until you accept them. For the sprint report, a status can also say whether development is finished; otherwise the name and the place of the column decide.">
      <NativeSelect label="Level" maw={480} value={level} data={levels} onChange={(e) => { setParams({ level: e.currentTarget.value }, { replace: true }); setChanges({}); preview.reset(); }} />
      <Loaded query={statuses}>
        {(view) => (
          <Card withBorder component="section" aria-labelledby="statuses-title">
            <Title order={2} size="h4" id="statuses-title">Status mapping: {view.title}</Title>
            {view.needsDecision > 0 && <Alert color="yellow" mt="xs">{plural(view.needsDecision, 'status needs', 'statuses need')} a decision. Items with such a status are left out of the flow figures.</Alert>}
            {!view.canEdit && <Text size="sm" c="dimmed" mt="xs">{view.level === 'Portfolio'
              ? 'Only administrators change the mapping for all organisations, because it also applies to organisations others cannot see. Choose an organisation or project instead.'
              : 'Changing this organisation\'s mapping needs access to its private data, because it also applies to its private boards. Choose a project instead.'}</Text>}
            <Stack mt="sm" gap="xs"><DataTable columns={statusColumns(view.canEdit)} rows={view.statuses} rowKey={(s) => s.key} state={state} minWidth={720} /></Stack>
            {view.canEdit && pending > 0 && (
              <Stack mt="md" gap="xs">
                {preview.data && (
                  <Text size="sm" role="status">Effect over the last twelve weeks: completed {number(preview.data.before.completed)} → {number(preview.data.after.completed)}, median cycle time {days(preview.data.before.medianCycleDays)} → {days(preview.data.after.medianCycleDays)}, coverage {percent(preview.data.before.cycleCoverage)} → {percent(preview.data.after.cycleCoverage)}, unmapped items {number(preview.data.before.unmapped)} → {number(preview.data.after.unmapped)}.</Text>
                )}
                {(preview.error ?? save.error) && <ErrorMessage error={(preview.error ?? save.error)!} />}
                <Group>
                  <Button variant="default" onClick={() => { setChanges({}); preview.reset(); }}>Cancel</Button>
                  <Button variant="default" loading={preview.isPending} onClick={() => preview.mutate(undefined)}>Show the effect</Button>
                  <Button loading={save.isPending} onClick={() => save.mutate(undefined, { onSuccess: () => { setChanges({}); preview.reset(); } })}>Save {plural(pending, 'change')}</Button>
                </Group>
              </Stack>
            )}
          </Card>
        )}
      </Loaded>
      <RulesSection organisationId={organisationId} projectId={projectId} />
      <HealthWeightsSection organisationId={organisationId} projectLevel={projectId !== undefined} />
    </Page>
  );
}

function RulesSection({ organisationId, projectId }: { organisationId?: number; projectId?: number }) {
  const rules = useQuery({ queryKey: ['data', 'rules'], queryFn: () => unwrap(client.GET('/api/rules')) });
  const [form, setForm] = useState({ purpose: 'WorkType', matchOn: 'Label', matchValue: '', result: '', priority: '10' });
  const add = useChange(() => unwrap(client.POST('/api/rules', { body: {
    organisationId: organisationId ?? null, projectId: projectId ?? null, purpose: form.purpose as 'WorkType' | 'Blocked', matchOn: form.matchOn as 'Label' | 'IssueType',
    matchValue: form.matchValue, result: form.purpose === 'WorkType' ? form.result : null, priority: Number(form.priority) || 0 } })), 'data');
  const remove = useChange((id: number) => unwrap(client.DELETE('/api/rules/{id}', { params: { path: { id } } })), 'data');
  const here = (rules.data ?? []).filter((r) => (r.projectId ?? undefined) === projectId && (projectId !== undefined || (r.organisationId ?? undefined) === organisationId));
  return (
    <Card withBorder component="section" aria-labelledby="rules-title">
      <Title order={2} size="h4" id="rules-title"><Group gap="xs"><IconSettings size={18} aria-hidden />Rules on this level</Group></Title>
      <Text size="sm" c="dimmed" mb="sm">Work type: the GitHub issue type wins; otherwise the first matching rule by priority. Blocked: an open item with a matching label counts as blocked, as does a blocked status.</Text>
      <Loaded query={rules}>
        {() => here.length === 0 ? <Text size="sm">No rules on this level.</Text> : (
          <Table>
            <Table.Thead><Table.Tr><Table.Th>Purpose</Table.Th><Table.Th>When</Table.Th><Table.Th>Result</Table.Th><Table.Th ta="right">Priority</Table.Th><Table.Th /></Table.Tr></Table.Thead>
            <Table.Tbody>{here.map((r) => (
              <Table.Tr key={r.id}>
                <Table.Td>{r.purpose === 'WorkType' ? 'Work type' : 'Blocked'}</Table.Td>
                <Table.Td>{r.matchOn === 'Label' ? 'Label' : 'Issue type'} is “{r.matchValue}”</Table.Td>
                <Table.Td>{r.result ?? 'Blocked'}</Table.Td>
                <Table.Td ta="right">{r.priority}</Table.Td>
                <Table.Td ta="right"><Button size="compact-xs" variant="subtle" color="red" loading={remove.isPending && remove.variables === r.id} onClick={() => remove.mutate(r.id)} aria-label={`Remove rule for ${r.matchValue}`}>Remove</Button></Table.Td>
              </Table.Tr>
            ))}</Table.Tbody>
          </Table>
        )}
      </Loaded>
      <Group align="flex-end" mt="md">
        <NativeSelect label="Purpose" value={form.purpose} onChange={(e) => setForm({ ...form, purpose: e.currentTarget.value })} data={[{ value: 'WorkType', label: 'Work type' }, { value: 'Blocked', label: 'Blocked' }]} />
        <NativeSelect label="Match on" value={form.matchOn} onChange={(e) => setForm({ ...form, matchOn: e.currentTarget.value })} data={[{ value: 'Label', label: 'Label' }, { value: 'IssueType', label: 'Issue type' }]} />
        <TextInput label="Value" value={form.matchValue} onChange={(e) => setForm({ ...form, matchValue: e.currentTarget.value })} />
        {form.purpose === 'WorkType' && <TextInput label="Work type" value={form.result} onChange={(e) => setForm({ ...form, result: e.currentTarget.value })} />}
        <TextInput label="Priority" type="number" w={90} value={form.priority} onChange={(e) => setForm({ ...form, priority: e.currentTarget.value })} />
        <Button loading={add.isPending} onClick={() => add.mutate(undefined, { onSuccess: () => setForm({ ...form, matchValue: '', result: '' }) })}>Add rule</Button>
      </Group>
      {add.error && <ErrorMessage error={add.error} />}
      {remove.error && <ErrorMessage error={remove.error} />}
    </Card>
  );
}

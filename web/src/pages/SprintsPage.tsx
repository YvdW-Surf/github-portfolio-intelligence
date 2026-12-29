import { Alert, Anchor, Card, Group, NativeSelect, SimpleGrid, Table, Text, Title } from '@mantine/core';
import { IconRun } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { Link } from 'react-router';
import { client, unwrap, useProjects, type AttentionReason, type SprintFigures, type SprintItem, type SprintReport } from '../api';
import { DotChart, GroupedBars, StackedArea, type Dot } from '../charts';
import { ExportButton, isoDate } from '../csv';
import { DataTable, moment, path, scoped, useTableState, type Column } from '../table';
import { Empty, Loaded, Page, formatDate, number, plural } from '../ui';
import { ViewsMenu } from '../views';
import { Figure, days, percent } from './FlowPages';

const development = 'var(--chart-wip)', delivered = 'var(--chart-delivered)', done = 'var(--chart-done)';
const stageLabels = { Backlog: 'Not started', Development: 'In development', Delivered: 'Delivered', Done: 'Done' } as const;

/** The figures of a sprint that open a list of items. The key is in the address. */
const lists = {
  started: 'Started', inProgress: 'Still in progress', carriedOver: 'Carried over', delivered: 'Delivered', done: 'Done', returned: 'Returned after delivery',
  planned: 'Planned', plannedDelivered: 'Planned and delivered', unplanned: 'Delivered without being planned', scopeAtStart: 'In the sprint at the start', scopeAdded: 'Added during the sprint', scopeRemoved: 'Removed during the sprint', skippedDevelopment: 'Delivered without In progress', skippedDelivery: 'Done without Delivered', undated: 'Moved, date not known',
} as const;
type ListKey = keyof typeof lists;

const shortDate = (day: string) => new Date(`${day}T00:00:00`).toLocaleDateString(undefined, { day: 'numeric', month: 'short' });
const title = (s: SprintFigures) => s.period.title || `${shortDate(s.period.firstDay)} to ${shortDate(s.period.lastDay)}`;
const change = (now: number, before: number | undefined) => (before === undefined ? '' : now === before ? 'Same as the sprint before' : `${now > before ? 'Up' : 'Down'} ${number(Math.abs(now - before))} from the sprint before`);
const share = (part: number, whole: number) => (whole === 0 ? '–' : percent(part / whole));

export function SprintsPage() {
  const state = useTableState();
  const projects = useProjects();
  const boards = (projects.data ?? []).filter((p) => !p.isClosed && !p.missingSince).sort((a, b) => Number(b.hasIterations) - Number(a.hasIterations) || a.title.localeCompare(b.title));
  // The first board with sprints, so that the page opens with something to read.
  const id = Number(state.params.get('project')) || boards[0]?.id;
  const query = useQuery({ queryKey: ['data', 'sprints', id], enabled: !!id, queryFn: () => unwrap(client.GET('/api/sprints', { params: { query: { project: id! } } })) });
  const choose = (project: string) => state.change((p) => { for (const key of [...p.keys()]) p.delete(key); p.set('project', project); });
  const option = (p: (typeof boards)[number]) => ({ value: String(p.id), label: `${p.title} (${p.organisation})` });
  return (
    <Page title="Sprint report" actions={<ViewsMenu />} description="What happened in each sprint, counted from the moves of issues on the board. Counts are numbers of items; times are calendar days.">
      <Loaded query={projects}>
        {() => boards.length === 0 ? <Empty icon={IconRun} title="No open boards">There is no open project board you may see.</Empty> : (
          <>
            <Group align="flex-end">
              <NativeSelect label="Board" value={id ?? ''} onChange={(e) => choose(e.currentTarget.value)}
                data={[{ group: 'With iterations', items: boards.filter((b) => b.hasIterations).map(option) }, { group: 'Without iterations', items: boards.filter((b) => !b.hasIterations).map(option) }].filter((g) => g.items.length > 0)} />
              {query.data && query.data.report.sprints.length > 0 && <SprintChoice view={query.data} state={state} />}
            </Group>
            <Loaded query={query}>{(view) => <Report view={view} state={state} />}</Loaded>
          </>
        )}
      </Loaded>
    </Page>
  );
}

type State = ReturnType<typeof useTableState>;
const selected = (view: SprintReport, state: State) => {
  const { sprints } = view.report;
  const index = sprints.findIndex((s) => s.period.firstDay === state.params.get('sprint'));
  return index < 0 ? sprints.length - 1 : index;
};

function SprintChoice({ view, state }: { view: SprintReport; state: State }) {
  const { sprints } = view.report;
  return <NativeSelect label="Sprint" value={sprints[selected(view, state)]!.period.firstDay} onChange={(e) => { const { value } = e.currentTarget; state.change((p) => p.set('sprint', value)); }}
    data={[...sprints].reverse().map((s) => ({ value: s.period.firstDay, label: `${title(s)}${s.isRunning ? ' (running)' : ''}` }))} />;
}

function Report({ view, state }: { view: SprintReport; state: State }) {
  const { sprints, developmentTarget: sle, releaseTarget, forecast, flow } = view.report;
  if (sprints.length === 0) return <Empty icon={IconRun} title="No sprint has started yet">The iterations of this board are all in the future.</Empty>;
  const index = selected(view, state);
  const s = sprints[index]!, before = sprints[index - 1];
  const items = new Map(view.items.map((i) => [i.workItemId, i]));
  // Without a record of the scope, an empty list would look like a sprint without changes.
  const available = (Object.keys(lists) as ListKey[]).filter((key) => s.scope === 'Recorded' || !key.startsWith('scope'));
  const show = available.find((key) => key === state.params.get('show')) ?? 'inProgress';
  const link = (key: ListKey) => { const p = new URLSearchParams(state.params); p.set('project', String(view.projectId)); p.set('show', key); return `?${p}`; };
  const count = (key: ListKey, detail?: ReactNode) => <Figure label={lists[key]} value={number(s[key].length)} to={link(key)} detail={detail ?? change(s[key].length, before?.[key].length)} />;
  const time = (label: string, key: ListKey, stats: SprintFigures['development'], total: number) => (
    <Figure label={label} value={days(stats.median)} to={link(key)} detail={`${stats.median === null ? 'Median needs 5 items. ' : 'Median. '}Known for ${number(stats.count)} of ${plural(total, 'item')}`} />
  );
  const statuses = (stage: keyof typeof stageLabels) => view.statuses.filter((x) => x.stage === stage).map((x) => x.name);
  const recent = sprints.slice(-12);
  return (
    <>
      <Text size="sm" c="dimmed">
        {formatDate(s.period.firstDay)} to {formatDate(s.period.lastDay)}{s.isRunning && ', still running: figures are until now'}. {!view.hasIterations && 'This board has no iterations, so fixed periods of two weeks are used. '}
        In development: {statuses('Development').join(', ') || 'no column'}. Delivered: {statuses('Delivered').join(', ') || 'no column'}. Done: {statuses('Done').join(', ') || 'no column'}.
        {view.leftOut > 0 && ` ${plural(view.leftOut, 'issue')} left out: excluded, or with a status without a meaning.`}
      </Text>
      {s.undated.length > 0 && <Text size="sm" c="dimmed">Not counted: {plural(s.undated.length, 'item')} found in another column, for which GitHub gives no date. They may have moved long before this sprint. <Anchor component={Link} to={link('undated')}>Show the items</Anchor></Text>}
      {statuses('Delivered').length === 0 && <Alert color="yellow">No column on this board counts as delivered, so delivery and both lead times stay empty. <Anchor component={Link} to={`/configuration?level=project:${view.projectId}`}>Set the statuses</Anchor></Alert>}
      {!sprints.at(-1)!.isRunning && <Alert color="yellow" title="No sprint is running">The latest iteration ended on {formatDate(sprints.at(-1)!.period.lastDay)}. Moves after that day are in no sprint, until the board gets a new iteration on GitHub. The charts of open work, the SLE and the forecast are up to date.</Alert>}
      <Attention view={view} state={scoped(state, 'now-')} />
      <SimpleGrid cols={{ base: 1, xs: 2, md: 4 }}>
        {count('started')}
        {count('inProgress', <>{plural(s.inProgress.length - s.carriedOver.length, 'item')} started this sprint, {number(s.carriedOver.length)} carried over</>)}
        {count('delivered')}
        {count('done')}
        {time('Development lead time', 'delivered', s.development, s.delivered.length)}
        {time('Release lead time', 'done', s.release, s.done.length)}
        {view.hasIterations
          ? <Figure label="Planned and delivered" value={`${number(s.plannedDelivered.length)} of ${number(s.planned.length)}`} to={link('planned')} detail={`${plural(s.unplanned.length, 'other item')} delivered without being planned`} />
          : count('carriedOver')}
        {count('returned', 'Rework: moved back after delivery')}
      </SimpleGrid>
      <SimpleGrid cols={{ base: 1, md: 3 }}>
        <Target title="Suggested SLE for development" target={sle} what="delivered" text="of items are delivered within" extra={s.withinTarget !== null ? `In this sprint: ${percent(s.withinTarget)}.` : undefined} />
        <Target title="Release, from delivered to done" target={releaseTarget} what="done" text="of delivered items are done within" />
        <Card withBorder component="section" aria-labelledby="forecast-title">
          <Title order={2} size="h4" id="forecast-title">Forecast for a next sprint</Title>
          {forecast ? <><Text size="xl" fw={700}>{plural(forecast.atLeast85, 'item')} or more</Text>
            <Text size="sm">85% chance to deliver this many in {plural(forecast.days, 'day')}. 50% chance of {number(forecast.atLeast50)} or more.</Text>
            <Text size="xs" c="dimmed">From the pace of the last {number(forecast.basedOnDays)} days, simulated 10,000 times. No estimates needed.</Text></>
            : <Text size="sm">Needs 20 deliveries in the last six months.</Text>}
        </Card>
      </SimpleGrid>

      {s.scope && <Scope sprint={s} items={items} link={link} />}

      <Card withBorder component="section" aria-labelledby="items-title">
        <Group justify="space-between" mb="xs">
          <Title order={2} size="h4" id="items-title">{lists[show]}: {title(s)}</Title>
          <NativeSelect aria-label="Items to list" size="xs" value={show} onChange={(e) => { const { value } = e.currentTarget; state.change((p) => p.set('show', value)); }} data={available.map((value) => ({ value, label: `${lists[value]} (${s[value].length})` }))} />
        </Group>
        <ItemTable key={`${show}-${index}`} rows={s[show].map((i) => items.get(i)).filter((i) => i !== undefined)} state={state} name={`sprint-${show.toLowerCase()}`} />
      </Card>

      <ColumnTimes view={view} index={index} name={title(s)} />
      <Slowest view={view} sprint={s} items={items} />

      <SimpleGrid cols={{ base: 1, md: 2 }}>
        <Aging view={view} stage="Development" title="Work item age" color={development} target={sle.days} median={sle.median} hint="Everything in development now, by days since it started. Dots above the SLE line take longer than 85% of past items." />
        <Aging view={view} stage="Delivered" title="Waiting for release" color={delivered} target={releaseTarget.days} median={releaseTarget.median} hint="Everything delivered but not done, by days since its delivery." />
        <Scatter view={view} />
        <GroupedBars title="Started, delivered and done per sprint" hint="More started than delivered means that work piles up." rows={recent} first="Sprint" name={title} short={(r) => shortDate(r.period.firstDay)}
          series={[{ label: 'Started', color: development, value: (r) => r.started.length }, { label: 'Delivered', color: delivered, value: (r) => r.delivered.length }, { label: 'Done', color: done, value: (r) => r.done.length }]} />
        <StackedArea title="Cumulative flow" hint="Items per stage at the end of each week. A band that grows wider shows where work waits." rows={flow} first="Week of" name={(r) => formatDate(r.week)} short={(r) => shortDate(r.week)}
          series={[{ label: 'Done since the start', color: done, value: (r) => r.done }, { label: 'Delivered', color: delivered, value: (r) => r.delivered }, { label: 'In development', color: development, value: (r) => r.development }]} />
        <Types sprints={recent} items={items} />
      </SimpleGrid>
      <Compared view={view} />
    </>
  );
}

/** What came in and went out after the sprint began, and how much of each was delivered. */
function Scope({ sprint: s, items, link }: { sprint: SprintFigures; items: Map<number, SprintItem>; link: (key: ListKey) => string }) {
  const removed = new Set(s.scopeRemoved);
  const rows: [label: string, ids: number[], key?: ListKey][] = [
    ['At the start', s.scopeAtStart, 'scopeAtStart'], ['Added later', s.scopeAdded, 'scopeAdded'], ['Removed', s.scopeRemoved, 'scopeRemoved'],
    [s.isRunning ? 'In the sprint now' : 'In the sprint at the end', [...s.scopeAtStart, ...s.scopeAdded].filter((i) => !removed.has(i))],
  ];
  const isDelivered = (id: number) => { const at = moment(items.get(id)?.deliveredBy); return at !== null && at < moment(s.period.to)!; };
  return (
    <Card withBorder component="section" aria-labelledby="scope-title">
      <Title order={2} size="h4" id="scope-title">Scope change: {title(s)}</Title>
      {s.scope === 'Pending' ? <Text size="sm">Known after the first synchronisation that follows the first day of the sprint. Planning on that day does not count as change.</Text>
        : s.scope === 'NotRecorded' ? <Text size="sm">Not recorded. The application did not read this board in the two days after the first day of the sprint, or did not record iterations yet, and GitHub keeps no history of them.</Text>
        : <>
          <Text size="sm" c="dimmed" mb="xs">The start is the first synchronisation after the first day. Changes are seen at a synchronisation, so one that was undone in between is missed.</Text>
          <Table.ScrollContainer minWidth={320}><Table verticalSpacing={6}>
            <Table.Thead><Table.Tr><Table.Th /><Table.Th ta="right">Items</Table.Th><Table.Th ta="right">Of which delivered</Table.Th></Table.Tr></Table.Thead>
            <Table.Tbody>{rows.map(([label, ids, key]) => { const part = ids.filter(isDelivered).length; return (
              <Table.Tr key={label}><Table.Td fw={key ? undefined : 700}>{key ? <Anchor component={Link} to={link(key)}>{label}</Anchor> : label}</Table.Td><Table.Td ta="right">{number(ids.length)}</Table.Td><Table.Td ta="right">{number(part)} ({share(part, ids.length)})</Table.Td></Table.Tr>
            ); })}</Table.Tbody>
          </Table></Table.ScrollContainer>
        </>}
    </Card>
  );
}

function Target({ title: name, target, text, what, extra }: { title: string; target: SprintReport['report']['developmentTarget']; text: string; what: string; extra?: string }) {
  const id = `target-${what}`;
  return (
    <Card withBorder component="section" aria-labelledby={id}>
      <Title order={2} size="h4" id={id}>{name}</Title>
      {target.days !== null ? <><Text size="xl" fw={700}>{plural(target.days, 'day')}</Text><Text size="sm">85% {text} {plural(target.days, 'day')}, half within {days(target.median)}. {extra}</Text></>
        : <Text size="sm">Needs 20 items with both moments known.</Text>}
      <Text size="xs" c="dimmed">From {plural(target.items, 'item')} {what} in the last {target.months} months.</Text>
    </Card>
  );
}

const options = (values: string[]) => [...new Set(values)].sort((a, b) => a.localeCompare(b)).map((value) => ({ value, label: value }));
const age = (i: SprintItem) => (i.ageDays === null ? '–' : `${i.ageIsMinimum ? 'at least ' : ''}${days(i.ageDays)}`);

function ItemTable({ rows, state, name }: { rows: SprintItem[]; state: State; name: string }) {
  const date = (key: string, label: string, value: (i: SprintItem) => string | null): Column<SprintItem> =>
    ({ key, label, sort: (i) => moment(value(i)), filter: { type: 'date', value }, cell: (i) => { const v = value(i); return v ? formatDate(v) : '–'; } });
  const time = (key: string, label: string, value: (i: SprintItem) => number | null, cell = (i: SprintItem) => days(value(i))): Column<SprintItem> => ({ key, label, right: true, sort: value, filter: { type: 'number', value }, cell });
  const columns: Column<SprintItem>[] = [
    { key: 'item', label: 'Item', sort: (i) => i.title, filter: { type: 'text', text: (i) => [i.title, i.repository] }, cell: (i) => <><Anchor component={Link} to={`/items/${i.workItemId}`}>{i.title}</Anchor><Text size="xs" c="dimmed">{i.repository}</Text></> },
    { key: 'status', label: 'Status now', sort: (i) => i.status, filter: { type: 'choice', values: (i) => (i.status ? [i.status] : []), options: options(rows.map((i) => i.status ?? '').filter(Boolean)) }, cell: (i) => i.status ?? '–' },
    { key: 'type', label: 'Type', sort: (i) => i.workType, filter: { type: 'choice', values: (i) => [i.workType], options: options(rows.map((i) => i.workType)) }, cell: (i) => i.workType },
    date('started', 'Started', (i) => i.startedAt), date('delivered', 'Delivered', (i) => i.deliveredAt), date('done', 'Done', (i) => i.doneAt),
    time('development', 'Development', (i) => i.developmentDays), time('release', 'Release', (i) => i.releaseDays), time('age', 'Age now', (i) => i.ageDays, age),
    time('sprints', 'Sprints', (i) => i.sprints, (i) => number(i.sprints)),
  ];
  return (
    <DataTable columns={columns} rows={rows} rowKey={(i) => i.workItemId} state={state} minWidth={1100} limit={10} count={{ total: rows.length, one: 'item' }}
      search={(i) => [i.title, i.repository, path(i.url), ...i.labels]}
      exported={{ name, columns: [['Item', (i) => i.title], ['Repository', (i) => i.repository], ['Status now', (i) => i.status], ['Type', (i) => i.workType], ['Started', (i) => isoDate(i.startedAt)], ['Delivered', (i) => isoDate(i.deliveredAt)],
        ['Done', (i) => isoDate(i.doneAt)], ['Development days', (i) => i.developmentDays], ['Release days', (i) => i.releaseDays], ['Age days', (i) => i.ageDays], ['Age is a minimum', (i) => i.ageIsMinimum], ['Sprints in development', (i) => i.sprints], ['Labels', (i) => i.labels.join('; ')], ['Address', (i) => i.url]] }} />
  );
}

const reasons = (view: SprintReport): Record<AttentionReason, string> => ({
  Blocked: 'Blocked', PastTarget: `Past the SLE of ${plural(view.report.developmentTarget.days ?? 0, 'day')}`, Stalled: `No move for ${plural(view.stalledDays, 'day')} or more`,
});

/** Always about today, whichever sprint is chosen. Items with the most reasons come first, then the oldest. */
function Attention({ view, state }: { view: SprintReport; state: State }) {
  const labels = reasons(view);
  const rows = view.items.filter((i) => i.attention.length > 0).sort((a, b) => b.attention.length - a.attention.length || (b.ageDays ?? 0) - (a.ageDays ?? 0));
  const open = new Set([...rows, ...view.items.filter((i) => i.stage === 'Development' && i.ageDays !== null)].map((i) => i.workItemId)).size;
  const moved = (i: SprintItem) => (i.movedDays === null ? '–' : `${i.movedIsMinimum ? 'at least ' : ''}${days(i.movedDays)}`);
  const columns: Column<SprintItem>[] = [
    { key: 'item', label: 'Item', sort: (i) => i.title, filter: { type: 'text', text: (i) => [i.title, i.repository] }, cell: (i) => <><Anchor component={Link} to={`/items/${i.workItemId}`}>{i.title}</Anchor><Text size="xs" c="dimmed">{i.repository}</Text></> },
    { key: 'why', label: 'Why', sort: (i) => i.attention.length, filter: { type: 'choice', values: (i) => i.attention, options: Object.entries(labels).map(([value, label]) => ({ value, label })) }, cell: (i) => i.attention.map((a) => <Text key={a} size="sm" style={{ whiteSpace: 'nowrap' }}>{labels[a]}</Text>) },
    { key: 'status', label: 'Status now', sort: (i) => i.status, filter: { type: 'choice', values: (i) => (i.status ? [i.status] : []), options: options(rows.map((i) => i.status ?? '').filter(Boolean)) }, cell: (i) => i.status ?? '–' },
    { key: 'age', label: 'Age', right: true, sort: (i) => i.ageDays, filter: { type: 'number', value: (i) => i.ageDays }, cell: age },
    { key: 'moved', label: 'Since last move', right: true, sort: (i) => i.movedDays, filter: { type: 'number', value: (i) => i.movedDays }, cell: moved },
    { key: 'activity', label: 'Last activity on GitHub', sort: (i) => moment(i.lastActivityAt), filter: { type: 'date', value: (i) => i.lastActivityAt }, cell: (i) => (i.lastActivityAt ? formatDate(i.lastActivityAt) : '–') },
  ];
  return (
    <Card withBorder component="section" aria-labelledby="attention-title">
      <Title order={2} size="h4" id="attention-title">Needs attention today</Title>
      {rows.length === 0 ? <Text size="sm">Nothing now: no open item is blocked, stalled or older than the SLE.</Text> : <>
        <Text size="sm" c="dimmed" mb="xs">{number(rows.length)} of {plural(open, 'open item')}, whichever sprint is chosen. An item can be active on GitHub without moving on the board; the last column shows that.</Text>
        <DataTable columns={columns} rows={rows} rowKey={(i) => i.workItemId} state={state} minWidth={1000} limit={5} count={{ total: rows.length, one: 'item' }}
          exported={{ name: 'sprint-attention', columns: [['Item', (i) => i.title], ['Repository', (i) => i.repository], ['Why', (i) => i.attention.map((a) => labels[a]).join('; ')], ['Status now', (i) => i.status], ['Age days', (i) => i.ageDays], ['Age is a minimum', (i) => i.ageIsMinimum],
            ['Days since last move', (i) => i.movedDays], ['Last activity', (i) => isoDate(i.lastActivityAt)], ['Address', (i) => i.url]] }} />
      </>}
    </Card>
  );
}

function ColumnTimes({ view, index, name }: { view: SprintReport; index: number; name: string }) {
  // One scale for all bars. The bar repeats the median beside it, so it needs no text of its own.
  const most = Math.max(1, ...view.columns.map((c) => c.recent.median ?? 0));
  const color = { Backlog: 'var(--flow-todo)', Development: development, Delivered: delivered, Done: done };
  const cell = (value: number | null, count: number) => (count === 0 ? '–' : value === null ? <Text span size="sm" c="dimmed">too few</Text> : days(value));
  return (
    <Card withBorder component="section" aria-labelledby="columns-title">
      <Title order={2} size="h4" id="columns-title">Time per column</Title>
      <Text size="sm" c="dimmed" mb="xs">Where work spends its time. An item counts when it leaves a column, with all its visits together. A median needs 5 items, the 85% value 20.</Text>
      <Table.ScrollContainer minWidth={900}>
        <Table verticalSpacing={6}>
          <Table.Thead>
            <Table.Tr><Table.Th rowSpan={2}>Column</Table.Th><Table.Th rowSpan={2} ta="right">Items now</Table.Th><Table.Th colSpan={4}>Last six months</Table.Th><Table.Th colSpan={2} ta="right">{name}</Table.Th></Table.Tr>
            <Table.Tr><Table.Th aria-hidden w="22%" /><Table.Th ta="right">Median</Table.Th><Table.Th ta="right">85% within</Table.Th><Table.Th ta="right">Items</Table.Th><Table.Th ta="right">Median</Table.Th><Table.Th ta="right">Items</Table.Th></Table.Tr>
          </Table.Thead>
          <Table.Tbody>{view.columns.map((c) => { const now = c.sprints[index]!; return (
            <Table.Tr key={c.name}>
              <Table.Td>{c.name}<Text size="xs" c="dimmed">{stageLabels[c.stage]}</Text></Table.Td>
              <Table.Td ta="right">{number(c.now)}</Table.Td>
              <Table.Td aria-hidden><div className="bar" style={{ width: `${((c.recent.median ?? 0) / most) * 100}%`, background: color[c.stage] }} /></Table.Td>
              <Table.Td ta="right">{cell(c.recent.median, c.recent.count)}</Table.Td><Table.Td ta="right">{cell(c.recent.p85, c.recent.count)}</Table.Td><Table.Td ta="right">{number(c.recent.count)}</Table.Td>
              <Table.Td ta="right">{cell(now.median, now.count)}</Table.Td><Table.Td ta="right">{number(now.count)}</Table.Td>
            </Table.Tr>
          ); })}</Table.Tbody>
        </Table>
      </Table.ScrollContainer>
    </Card>
  );
}

/** Where the slowest items of a sprint spent their development time. */
function Slowest({ view, sprint, items }: { view: SprintReport; sprint: SprintFigures; items: Map<number, SprintItem> }) {
  const rows = sprint.delivered.map((i) => items.get(i)).filter((i) => i !== undefined && i.developmentDays !== null).sort((a, b) => b!.developmentDays! - a!.developmentDays!).slice(0, 5) as SprintItem[];
  const columns = view.statuses.map((s, n) => ({ ...s, n })).filter((s) => s.stage === 'Development');
  return (
    <Card withBorder component="section" aria-labelledby="slowest-title">
      <Title order={2} size="h4" id="slowest-title">Slowest deliveries: {title(sprint)}</Title>
      {rows.length === 0 ? <Text size="sm">No item with a known development time was delivered in this sprint.</Text> : <>
        <Text size="sm" c="dimmed" mb="xs">The five that took longest from started to delivered, and where that time went. Worth a look in the retrospective.</Text>
        <Table.ScrollContainer minWidth={700}><Table verticalSpacing={6}>
          <Table.Thead><Table.Tr><Table.Th>Item</Table.Th><Table.Th ta="right">Development</Table.Th>{columns.map((c) => <Table.Th key={c.n} ta="right">{c.name}</Table.Th>)}<Table.Th ta="right">Other columns</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>{rows.map((i) => { const rest = i.developmentDays! - columns.reduce((sum, c) => sum + (i.columnDays[c.n] ?? 0), 0); return (
            <Table.Tr key={i.workItemId}><Table.Td><Anchor component={Link} to={`/items/${i.workItemId}`}>{i.title}</Anchor><Text size="xs" c="dimmed">{i.repository}</Text></Table.Td><Table.Td ta="right">{days(i.developmentDays)}</Table.Td>
              {columns.map((c) => <Table.Td key={c.n} ta="right">{days(i.columnDays[c.n] ?? null)}</Table.Td>)}<Table.Td ta="right">{rest < 0.05 ? '–' : days(rest)}</Table.Td></Table.Tr>
          ); })}</Table.Tbody>
        </Table></Table.ScrollContainer>
        <Text size="xs" c="dimmed">Other columns: back in the backlog, delivered and returned, or in a column that is no longer on the board.</Text>
      </>}
    </Card>
  );
}

/** Items in one stage now, in the columns of the board. Dots with the same age stand beside each other. */
function Aging({ view, stage, title: name, color, target, median, hint }: { view: SprintReport; stage: 'Development' | 'Delivered'; title: string; color: string; target: number | null; median: number | null; hint: string }) {
  const { sprints } = view.report;
  const running = new Set(sprints.at(-1)?.isRunning ? sprints.at(-1)!.inProgress : []);
  const open = view.items.filter((i) => i.stage === stage && i.ageDays !== null && (stage === 'Delivered' || running.has(i.workItemId) || !sprints.at(-1)?.isRunning));
  const columns = [...new Set([...view.statuses.filter((s) => s.stage === stage).map((s) => s.name), ...open.map((i) => i.status ?? '')])];
  const dots = columns.flatMap((column, c): Dot[] => {
    const inside = open.filter((i) => (i.status ?? '') === column).sort((a, b) => a.ageDays! - b.ageDays!);
    return inside.map((i, n) => ({ id: i.workItemId, x: (c + 0.5 + (((n * 0.618) % 1) - 0.5) * 0.7) / columns.length, days: i.ageDays!, title: i.title, text: `${i.title}: ${age(i)}, ${i.status}` }));
  });
  if (dots.length === 0) return <Card withBorder component="section"><Title order={2} size="h4">{name}</Title><Text size="sm">Nothing here now.</Text></Card>;
  const lines = [...(target !== null ? [{ value: target, label: `85% within ${plural(target, 'day')}` }] : []), ...(median !== null ? [{ value: median, label: `Half within ${days(median)}` }] : [])];
  return <DotChart title={name} hint={hint} dots={dots} color={color} lines={lines} separators={columns.slice(1).map((_, i) => (i + 1) / columns.length)}
    labels={columns.map((column, c) => ({ x: (c + 0.5) / columns.length, text: `${column} (${open.filter((i) => (i.status ?? '') === column).length})` }))} />;
}

function Scatter({ view }: { view: SprintReport }) {
  const { days: target, median, months } = view.report.developmentTarget;
  const end = Date.now(), from = new Date(); from.setMonth(from.getMonth() - months);
  const place = (at: string | number) => (new Date(at).getTime() - from.getTime()) / (end - from.getTime());
  const dots = view.items.filter((i) => i.developmentDays !== null && i.deliveredAt && place(i.deliveredAt) >= 0)
    .map((i): Dot => ({ id: i.workItemId, x: place(i.deliveredAt!), days: i.developmentDays!, title: i.title, text: `${i.title}: ${days(i.developmentDays)}, delivered ${formatDate(i.deliveredAt!)}` }));
  if (dots.length === 0) return <Card withBorder component="section"><Title order={2} size="h4">Development lead time per item</Title><Text size="sm">Nothing delivered with a known start in the last {months} months.</Text></Card>;
  return <DotChart title="Development lead time per item" hint={`Each dot is an item, on the day of its delivery, over the last ${months} months. The suggested SLE comes from these items.`} dots={dots} color={development}
    lines={[...(target !== null ? [{ value: target, label: `85% within ${plural(target, 'day')}` }] : []), ...(median !== null ? [{ value: median, label: `Half within ${days(median)}` }] : [])]}
    labels={[0, 0.25, 0.5, 0.75, 1].map((x) => ({ x, anchor: x === 0 ? 'start' as const : x === 1 ? 'end' as const : 'middle' as const, text: new Date(from.getTime() + x * (end - from.getTime())).toLocaleDateString(undefined, { day: 'numeric', month: 'short' }) }))} />;
}

/** The most common types get a column; the others share one. */
function Types({ sprints, items }: { sprints: SprintFigures[]; items: Map<number, SprintItem> }) {
  const typesOf = (s: SprintFigures) => s.delivered.map((i) => items.get(i)?.workType ?? 'Unclassified');
  const counts = new Map<string, number>();
  for (const type of sprints.flatMap(typesOf)) counts.set(type, (counts.get(type) ?? 0) + 1);
  const ordered = [...counts].sort((a, b) => b[1] - a[1]).map(([t]) => t);
  const shown = ordered.length > 5 ? ordered.slice(0, 4) : ordered;
  return (
    <Card withBorder component="section" aria-labelledby="types-title">
      <Title order={2} size="h4" id="types-title">Delivered work by type</Title>
      <Text size="sm" c="dimmed" mb="xs">From the GitHub issue type, then the rules under Configuration.</Text>
      {ordered.length === 0 ? <Text size="sm">Nothing delivered in these sprints.</Text> : <Table.ScrollContainer minWidth={420}><Table verticalSpacing={4}>
        <Table.Thead><Table.Tr><Table.Th>Sprint</Table.Th>{shown.map((t) => <Table.Th key={t} ta="right">{t}</Table.Th>)}{shown.length < ordered.length && <Table.Th ta="right">Other</Table.Th>}</Table.Tr></Table.Thead>
        <Table.Tbody>{[...sprints].reverse().slice(0, 8).map((s) => { const all = typesOf(s); return (
          <Table.Tr key={s.period.firstDay}><Table.Td>{title(s)}</Table.Td>{shown.map((t) => <Table.Td key={t} ta="right">{number(all.filter((x) => x === t).length)}</Table.Td>)}{shown.length < ordered.length && <Table.Td ta="right">{number(all.filter((x) => !shown.includes(x)).length)}</Table.Td>}</Table.Tr>
        ); })}</Table.Tbody>
      </Table></Table.ScrollContainer>}
    </Card>
  );
}

type Row = [label: string, (s: SprintFigures) => string | number, exported?: (s: SprintFigures) => number | null];

function Compared({ view }: { view: SprintReport }) {
  const rows = [...view.report.sprints].reverse();
  const size = (key: ListKey): Row => [lists[key], (s) => number(s[key].length), (s) => s[key].length];
  const main: Row[] = [size('started'), size('inProgress'), size('carriedOver'), size('delivered'), size('done'), size('returned'),
    ['Development, median', (s) => days(s.development.median), (s) => s.development.median], ['Release, median', (s) => days(s.release.median), (s) => s.release.median], ['Within the SLE', (s) => percent(s.withinTarget), (s) => s.withinTarget]];
  const scope = (key: ListKey, label: string): Row => [label, (s) => (s.scope === 'Recorded' ? number(s[key].length) : '–'), (s) => (s.scope === 'Recorded' ? s[key].length : null)];
  const plans: Row[] = view.hasIterations ? [scope('scopeAtStart', 'At the start'), scope('scopeAdded', 'Added later'), scope('scopeRemoved', 'Removed'), size('planned'), ['Planned and delivered', (s) => `${number(s.plannedDelivered.length)} (${share(s.plannedDelivered.length, s.planned.length)})`, (s) => s.plannedDelivered.length], size('unplanned')] : [];
  const quality: Row[] = [size('skippedDevelopment'), size('skippedDelivery'), size('undated'), ['Delivered in bulk', (s) => number(s.inBulk.length), (s) => s.inBulk.length],
    ['Development time known', (s) => share(s.development.count, s.delivered.length), (s) => s.development.count], ['Release time known', (s) => share(s.release.count, s.done.length), (s) => s.release.count]];
  const table = (columns: Row[], width: number) => (
    <Table.ScrollContainer minWidth={width} mah={420}>
      <Table verticalSpacing={6}>
        <Table.Thead><Table.Tr><Table.Th>Sprint</Table.Th>{columns.map(([label]) => <Table.Th key={label} ta="right">{label}</Table.Th>)}</Table.Tr></Table.Thead>
        <Table.Tbody>{rows.map((s) => <Table.Tr key={s.period.firstDay}><Table.Td miw={140}>{title(s)}{s.isRunning && <Text span size="xs" c="dimmed"> running</Text>}</Table.Td>{columns.map(([label, value]) => <Table.Td key={label} ta="right">{value(s)}</Table.Td>)}</Table.Tr>)}</Table.Tbody>
      </Table>
    </Table.ScrollContainer>
  );
  return (
    <>
      <Card withBorder component="section" aria-labelledby="compare-title">
        <Group justify="space-between" mb="xs"><Title order={2} size="h4" id="compare-title">All sprints</Title>
          <ExportButton name="sprints" rows={rows} columns={[['Sprint', title], ['First day', (s) => s.period.firstDay], ['Last day', (s) => s.period.lastDay], ...[...main, ...plans, ...quality].map(([label, , value]): [string, (s: SprintFigures) => number | null] => [label, value!])]} /></Group>
        {table([...main, ...plans], view.hasIterations ? 1500 : 960)}
        {view.hasIterations && <Text size="xs" c="dimmed">GitHub does not keep earlier iterations of a card. Planned is exact from the first synchronisation of this report onwards; for older sprints it misses cards that moved on to a later sprint.</Text>}
      </Card>
      <Card withBorder component="section" aria-labelledby="quality-title">
        <Title order={2} size="h4" id="quality-title">How well the board was kept</Title>
        <Text size="sm" c="dimmed" mb="xs">Items that skip a column have no lead time. The lower these numbers, the more the times above say. A topic for a retrospective.</Text>
        {table(quality, 760)}
      </Card>
    </>
  );
}

import { Anchor, Button, Card, Group, SimpleGrid, Table, Text, Title } from '@mantine/core';
import { IconChevronLeft, IconChevronRight, IconCalendarOff } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { Link } from 'react-router';
import { client, unwrap, type ChangeKind, type ChangedBoard, type ChangedCard, type WeekChanges } from '../api';
import { ExportButton, isoDate } from '../csv';
import { Empty, Loaded, Page, formatDate, number, plural } from '../ui';
import { ViewsMenu } from '../views';
import { Figure, FlowFilterBar, useFlowFilters } from './FlowPages';

const kinds: Record<ChangeKind, string> = {
  Added: 'New on the board', Started: 'Started', Delivered: 'Delivered', Done: 'Done', MovedBack: 'Moved back', BackAndForth: 'Moved and returned', PastTarget: 'Past the SLE',
};
const isKind = (value: string): value is ChangeKind => value in kinds;

/** Calendar days without a time zone: a week later is always the same weekday. */
const plusDays = (day: string, count: number) => new Date(Date.parse(`${day}T00:00:00Z`) + count * 86_400_000).toISOString().slice(0, 10);

const useWeek = (query: { week?: string; organisation?: number; project?: number }) =>
  useQuery({ queryKey: ['data', 'changes', query], queryFn: () => unwrap(client.GET('/api/changes', { params: { query } })) });

export function ChangesPage() {
  const filters = useFlowFilters();
  const week = useWeek({ week: filters.get('week') || undefined, organisation: filters.query.organisation, project: filters.query.project });
  return (
    <Page title="What changed" actions={<ViewsMenu />} description="What happened on the boards in one week, by comparing where each card was at the start and at the end. Counts are numbers of cards.">
      <FlowFilterBar filters={filters} period={false} />
      <Loaded query={week}>{(view) => <Week view={view} filters={filters} />}</Loaded>
    </Page>
  );
}

const link = (view: WeekChanges, keep: string, show?: ChangeKind) => `/changes?${[`week=${view.monday}`, keep, show && `show=${show}`].filter(Boolean).join('&')}`;
const period = (view: WeekChanges) => `${formatDate(view.monday)} to ${formatDate(view.sunday)}`;

function Totals({ view, keep }: { view: WeekChanges; keep: string }) {
  return (
    <SimpleGrid cols={{ base: 2, sm: 3, md: 4, xl: 7 }}>
      {view.totals.map((t) => (
        <Figure key={t.kind} label={kinds[t.kind]} value={number(t.cards)} to={link(view, keep, t.kind)}
          detail={<>{number(t.before)} the week before{t.inBulk > 0 && <><br />and {number(t.inBulk)} in bulk</>}</>} />
      ))}
    </SimpleGrid>
  );
}

function Week({ view, filters }: { view: WeekChanges; filters: ReturnType<typeof useFlowFilters> }) {
  const chosen = filters.get('show');
  const show = isKind(chosen) ? chosen : undefined;
  const boards = view.boards.map((b) => ({ ...b, cards: b.cards.filter((c) => !show || c.changes.some((x) => x.kind === show)) })).filter((b) => b.cards.length > 0);
  const rows = boards.flatMap((b) => b.cards.map((c) => ({ ...c, board: b })));
  return (
    <>
      <Group>
        <Button variant="default" size="xs" leftSection={<IconChevronLeft size={14} aria-hidden />} onClick={() => filters.set('week', plusDays(view.monday, -7))}>Week before</Button>
        <Title order={2} size="h4">{period(view)}{view.isRunning && ' (until now)'}</Title>
        <Button variant="default" size="xs" rightSection={<IconChevronRight size={14} aria-hidden />} disabled={view.isRunning} onClick={() => filters.set('week', plusDays(view.monday, 7))}>Week after</Button>
      </Group>
      <Totals view={view} keep={filters.keep} />
      <Group justify="space-between">
        <Text size="sm" role="status">
          {show && `Only: ${kinds[show]}. `}{plural(rows.length, 'card')} on {plural(boards.length, 'project')}.{' '}
          {show && <Anchor component={Link} to={link(view, filters.keep)} size="sm">Show all changes</Anchor>}
        </Text>
        <ExportButton name={`changes-${view.monday}`} rows={rows} columns={[['Item', (r) => r.title], ['Repository', (r) => r.repository], ['Project', (r) => r.board.title], ['Organisation', (r) => r.board.organisation], ['What happened', (r) => r.changes.map((c) => kinds[c.kind]).join('; ')],
          ['In bulk', (r) => r.changes.some((c) => c.inBulk)], ['Status before', (r) => r.statusBefore], ['Status after', (r) => r.statusAfter], ['Last change', (r) => isoDate(latest(r))], ['Type', (r) => r.workType], ['Labels', (r) => r.labels.join('; ')], ['Address', (r) => r.url]]} />
      </Group>
      {!show && view.undated > 0 && <Text size="sm" c="dimmed">Not counted: {plural(view.undated, 'card')} found in another column, for which GitHub gives no date. They may have moved long before this week.</Text>}
      {boards.length === 0 && <Empty icon={IconCalendarOff} title="Nothing here">{show ? `No card in this week under "${kinds[show]}".` : 'No card changed stage in this week.'}</Empty>}
      {boards.map((b) => <Board key={`${b.projectId}-${view.monday}-${show}`} board={b} />)}
      {!show && boards.length > 0 && view.quiet.length > 0 && <Text size="sm">No changes: {view.quiet.join(', ')}.</Text>}
    </>
  );
}

const latest = (c: ChangedCard) => c.changes.reduce((last, x) => (Date.parse(x.at) > Date.parse(last) ? x.at : last), c.changes[0]!.at);
const LIMIT = 15;

function Board({ board }: { board: ChangedBoard }) {
  const id = `board-${board.projectId}`;
  // A card with something that was not in bulk belongs in the list, with everything that happened to it.
  const isSingle = (c: ChangedCard) => c.changes.some((x) => !x.inBulk);
  const single = board.cards.filter(isSingle);
  const groups = new Map<string, ChangedCard[]>();
  for (const c of board.cards.filter((x) => !isSingle(x))) {
    const key = `${c.statusAfter ?? 'no status'} on ${formatDate(latest(c))}`;
    groups.set(key, [...(groups.get(key) ?? []), c]);
  }
  return (
    <Card withBorder component="section" aria-labelledby={id}>
      <Title order={3} size="h4" id={id}><Anchor component={Link} to={`/projects/${board.projectId}`} inherit>{board.title}</Anchor></Title>
      <Text size="xs" c="dimmed">{board.organisation}{board.targetDays !== null && ` · Suggested SLE: ${plural(board.targetDays, 'day')}`}</Text>
      {single.length > 0 && <Cards cards={single} />}
      {[...groups].map(([key, cards]) => <Bulk key={key} text={`${plural(cards.length, 'card')} moved in bulk, now in ${key}`} cards={cards} />)}
    </Card>
  );
}

/** One line for a clean-up or a release, so that it does not look like a week of separate work. */
function Bulk({ text, cards }: { text: string; cards: ChangedCard[] }) {
  const [open, setOpen] = useState(false);
  return (
    <div>
      <Group gap="sm" mt="xs"><Text size="sm">{text}</Text><Button size="compact-xs" variant="default" aria-expanded={open} onClick={() => setOpen((o) => !o)}>{open ? 'Hide cards' : 'Show cards'}</Button></Group>
      {open && <Cards cards={cards} />}
    </div>
  );
}

const moved = (c: ChangedCard) => {
  const after = c.statusAfter ?? 'No status';
  return c.statusBefore === null || c.statusBefore === c.statusAfter ? after : `${c.statusBefore} → ${after}`;
};

function Cards({ cards }: { cards: ChangedCard[] }) {
  const [all, setAll] = useState(false);
  return (
    <>
      <Table.ScrollContainer minWidth={760}>
        <Table verticalSpacing={6} layout="fixed">
          <Table.Thead><Table.Tr><Table.Th w="44%">Item</Table.Th><Table.Th w="20%">What happened</Table.Th><Table.Th w="22%">Status</Table.Th><Table.Th w="14%">Last change</Table.Th></Table.Tr></Table.Thead>
          <Table.Tbody>{(all ? cards : cards.slice(0, LIMIT)).map((c) => (
            <Table.Tr key={c.workItemId}>
              <Table.Td><Anchor component={Link} to={`/items/${c.workItemId}`} size="sm">{c.title}</Anchor><Text size="xs" c="dimmed">{c.repository}</Text></Table.Td>
              <Table.Td>{c.changes.map((x) => kinds[x.kind]).join(', ')}</Table.Td>
              <Table.Td>{moved(c)}</Table.Td>
              <Table.Td>{formatDate(latest(c))}</Table.Td>
            </Table.Tr>
          ))}</Table.Tbody>
        </Table>
      </Table.ScrollContainer>
      {!all && cards.length > LIMIT && <Button size="xs" variant="default" onClick={() => setAll(true)}>Show all {number(cards.length)}</Button>}
    </>
  );
}

/** The totals of the last full week on the portfolio page, for its organisation and project. */
export function ChangesWidget({ organisation, project }: { organisation?: number; project?: number }) {
  const week = useWeek({ organisation, project });
  const keep = [organisation && `organisation=${organisation}`, project && `project=${project}`].filter(Boolean).join('&');
  return (
    <section aria-labelledby="changes-title">
      <Group justify="space-between" mb="xs">
        <Title order={2} size="h4" id="changes-title">What changed last week</Title>
        {week.data && <Anchor component={Link} to={link(week.data, keep)} size="sm">See the cards of {period(week.data)}</Anchor>}
      </Group>
      <Loaded query={week}>{(view) => <Totals view={view} keep={keep} />}</Loaded>
    </section>
  );
}

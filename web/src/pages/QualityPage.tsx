import { Alert, Anchor, Card, List, Table, Text, Title } from '@mantine/core';
import { IconCircleCheck } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router';
import { client, unwrap, type QualityCard, type QualityProblem, type QualityReport } from '../api';
import { DataTable, path, useTableState, type Column } from '../table';
import { Empty, Loaded, Page, formatDate, number, plural } from '../ui';
import { ViewsMenu } from '../views';
import { days } from './FlowPages';

/** In the order of the columns, with what to do about it. */
const problems = (longDays: number): Record<QualityProblem, [label: string, advice: string]> => ({
  LongDelivered: [`Delivered for over ${plural(longDays, 'day')}`, 'Move the card to Done if the work is released. A closed issue in Delivered is fine until then.'],
  LongInDevelopment: [`In development for over ${plural(longDays, 'day')}`, 'Finish it, or move it back to the backlog.'],
  ClosedNotDone: ['Closed, but not delivered or done', 'Move the card to the column where it belongs, or reopen the issue.'],
  OpenInDone: ['Done, but still open', 'Close the issue on GitHub, or move the card back.'],
  NoStatus: ['No status', 'Give the card a status on the board. Until then the figures leave it out.'],
  UnknownStatus: ['Status without a meaning', 'An editor can give the status a meaning under Configuration. Until then the figures leave the card out.'],
  EndedSprint: ['In development in an ended sprint', 'Move it to the current sprint, or take it out of the sprint.'],
});

export function QualityPage() {
  const query = useQuery({ queryKey: ['data', 'quality'], queryFn: () => unwrap(client.GET('/api/data-quality')) });
  return (
    <Page title="Data quality" actions={<ViewsMenu />} description="Cards that make the figures less reliable, so that a team can correct them on GitHub. Corrections show here after the next synchronisation.">
      <Loaded query={query}>{(view) => <Report view={view} />}</Loaded>
    </Page>
  );
}

function Report({ view }: { view: QualityReport }) {
  const state = useTableState();
  const labels = problems(view.longDays);
  const keys = Object.keys(labels) as QualityProblem[];
  if (view.boards.length === 0) return <Empty icon={IconCircleCheck} title="No open boards">There is no open project board you may see.</Empty>;
  const found = keys.filter((k) => view.cards.some((c) => c.problems.includes(k)));
  const count = (k: QualityProblem, project?: number) => view.cards.filter((c) => (project === undefined || c.projectId === project) && c.problems.includes(k)).length;
  const withCards = view.boards.filter((b) => view.cards.some((c) => c.projectId === b.projectId));
  const clean = view.boards.filter((b) => !withCards.includes(b) && !b.sprintsEndedOn);
  const ended = view.boards.filter((b) => b.sprintsEndedOn);
  const link = (problem: QualityProblem, project?: number) => `?${new URLSearchParams({ problem, ...(project && { project: String(project) }) })}`;
  const figure = (k: QualityProblem, board?: QualityReport['boards'][number]) => {
    const value = count(k, board?.projectId);
    return value === 0 ? <Text span size="sm" c="dimmed">0</Text>
      : <Anchor component={Link} to={link(k, board?.projectId)} size="sm" aria-label={`${labels[k][0]}, ${board?.title ?? 'all projects'}: ${number(value)}`}>{number(value)}</Anchor>;
  };
  return (
    <>
      {ended.length > 0 && (
        <Alert color="yellow" title="Boards without a current sprint">
          <List size="sm">{ended.map((b) => (
            <List.Item key={b.projectId}><Anchor href={b.url} target="_blank" rel="noreferrer" size="sm">{b.title}</Anchor>: the last iteration ended on {formatDate(b.sprintsEndedOn!)}, and cards have moved since. Add a new iteration on GitHub.</List.Item>
          ))}</List>
        </Alert>
      )}
      {view.cards.length > 0 && (
        <Card withBorder component="section" aria-labelledby="boards-title">
          <Title order={2} size="h4" id="boards-title">Per project</Title>
          <Text size="sm" c="dimmed" mb="xs">Select a number to list those cards below. A card can have more than one problem.</Text>
          <Table.ScrollContainer minWidth={420 + found.length * 120}>
            <Table verticalSpacing={6}>
              <Table.Thead><Table.Tr style={{ verticalAlign: 'bottom' }}><Table.Th>Project</Table.Th><Table.Th ta="right">Cards checked</Table.Th>{found.map((k) => <Table.Th key={k} ta="right">{labels[k][0]}</Table.Th>)}</Table.Tr></Table.Thead>
              <Table.Tbody>
                {withCards.map((b) => (
                  <Table.Tr key={b.projectId}>
                    <Table.Td><Anchor component={Link} to={`/projects/${b.projectId}`} size="sm">{b.title}</Anchor><Text size="xs" c="dimmed">{b.organisation}</Text></Table.Td>
                    <Table.Td ta="right">{number(b.cards)}</Table.Td>
                    {found.map((k) => <Table.Td key={k} ta="right">{figure(k, b)}</Table.Td>)}
                  </Table.Tr>
                ))}
              </Table.Tbody>
              <Table.Tfoot><Table.Tr><Table.Th>Total</Table.Th><Table.Th ta="right">{number(withCards.reduce((sum, b) => sum + b.cards, 0))}</Table.Th>{found.map((k) => <Table.Th key={k} ta="right">{figure(k)}</Table.Th>)}</Table.Tr></Table.Tfoot>
            </Table>
          </Table.ScrollContainer>
        </Card>
      )}
      {clean.length > 0 && <Text size="sm">No problems found: {clean.map((b) => b.title).join(', ')}.</Text>}
      {view.cards.length > 0 && <>
        <Card withBorder component="section" aria-labelledby="cards-title">
          <Title order={2} size="h4" id="cards-title" mb="xs">Cards to look at</Title>
          <Cards view={view} labels={labels} found={found} state={state} />
        </Card>
        <Card withBorder component="section" aria-labelledby="advice-title">
          <Title order={2} size="h4" id="advice-title">What to do</Title>
          <Table verticalSpacing={6}><Table.Tbody>{found.map((k) => <Table.Tr key={k}><Table.Th w="32%">{labels[k][0]}</Table.Th><Table.Td>{labels[k][1]}</Table.Td></Table.Tr>)}</Table.Tbody></Table>
          <Text size="xs" c="dimmed" mt="xs">An old card that moves to Done counts as done on the day it is moved. Many cards moved in one go are marked as a bulk change.</Text>
        </Card>
      </>}
    </>
  );
}

function Cards({ view, labels, found, state }: { view: QualityReport; labels: ReturnType<typeof problems>; found: QualityProblem[]; state: ReturnType<typeof useTableState> }) {
  const rows = view.cards;
  const why = (c: QualityCard) => c.problems.map((p) => (p === 'UnknownStatus' ? `${labels[p][0]}: ${c.unknownStatuses.join(', ')}` : labels[p][0]));
  const boards = view.boards.filter((b) => rows.some((c) => c.projectId === b.projectId)).map((b) => ({ value: String(b.projectId), label: b.title }));
  const statuses = [...new Set(rows.map((c) => c.status).filter((s) => s !== null))].sort((a, b) => a.localeCompare(b)).map((value) => ({ value, label: value }));
  const columns: Column<QualityCard>[] = [
    { key: 'item', label: 'Item', sort: (c) => c.title, filter: { type: 'text', text: (c) => [c.title, c.repository] }, cell: (c) => <><Anchor component={Link} to={`/items/${c.workItemId}`}>{c.title}</Anchor><Text size="xs" c="dimmed">{c.repository}</Text></> },
    { key: 'project', label: 'Project', sort: (c) => c.project, filter: { type: 'choice', values: (c) => [String(c.projectId)], options: boards }, cell: (c) => c.project },
    { key: 'problem', label: 'Problem', sort: (c) => why(c)[0], filter: { type: 'choice', values: (c) => c.problems, options: found.map((value) => ({ value, label: labels[value][0] })) }, cell: (c) => why(c).map((w) => <Text key={w} size="sm">{w}</Text>) },
    { key: 'status', label: 'Status', sort: (c) => c.status, filter: { type: 'choice', values: (c) => (c.status ? [c.status] : []), options: statuses }, cell: (c) => <>{c.status ?? '–'}<Text size="xs" c="dimmed">{c.isClosed ? 'Closed issue' : 'Open issue'}</Text></> },
    { key: 'days', label: 'In this stage', right: true, sort: (c) => c.days, filter: { type: 'number', value: (c) => c.days }, cell: (c) => (c.days === null ? '–' : `${c.daysAreMinimum ? 'at least ' : ''}${days(Math.floor(c.days))}`) },
    { key: 'github', label: 'Correct it', cell: (c) => (c.url ? <Anchor href={c.url} target="_blank" rel="noreferrer" size="sm" aria-label={`Open ${c.title} on GitHub`}>Open on GitHub</Anchor> : '–') },
  ];
  return (
    <DataTable columns={columns} rows={rows} rowKey={(c) => `${c.projectId}-${c.workItemId}`} state={state} minWidth={1000} limit={25} count={{ total: rows.length, one: 'card' }}
      search={(c) => [c.title, c.repository, c.project, c.status, path(c.url), ...c.labels]}
      exported={{ name: 'data-quality', columns: [['Item', (c) => c.title], ['Repository', (c) => c.repository], ['Project', (c) => c.project], ['Organisation', (c) => c.organisation], ['Problem', (c) => why(c).join('; ')], ['Status', (c) => c.status],
        ['Closed on GitHub', (c) => c.isClosed], ['Days in this stage', (c) => c.days], ['Days are a minimum', (c) => c.daysAreMinimum], ['Labels', (c) => c.labels.join('; ')], ['Address', (c) => c.url]] }} />
  );
}

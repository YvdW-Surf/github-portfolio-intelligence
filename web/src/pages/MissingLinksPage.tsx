import { Anchor, Button, Card, Checkbox, Group, List, Text, TextInput, Title } from '@mantine/core';
import { IconCircleCheck } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router';
import { client, unwrap, useChange, type MissingLinkKind, type MissingLinks, type Ticket } from '../api';
import { DataTable, path, useTableState, type Column } from '../table';
import { Empty, ErrorMessage, Loaded, Page, number } from '../ui';
import { ViewsMenu } from '../views';
import { Steps, looks } from './TicketsPage';

const kinds: Record<MissingLinkKind, string> = { Checklist: 'In its checklist', Mention: 'Mentions it' };

export function MissingLinksPage({ canEdit }: { canEdit: boolean }) {
  const query = useQuery({ queryKey: ['data', 'missing-links'], queryFn: () => unwrap(client.GET('/api/tickets/missing-links')) });
  return (
    <Page title="Missing links" actions={<ViewsMenu />} description="What people wrote in open tickets, but did not make a link on GitHub. These are suggestions: you decide, and make the link on GitHub. A suggestion leaves the list after the next synchronisation.">
      <Loaded query={query}>{(view) => <Suggestions view={view} canEdit={canEdit} />}</Loaded>
    </Page>
  );
}

const status = (t: Ticket) => t.status ?? looks[t.stage][0];
const TicketCell = ({ ticket: t }: { ticket: Ticket }) => (
  <>
    {t.url ? <Anchor href={t.url} target="_blank" rel="noreferrer" size="sm">{t.title}</Anchor> : <Text size="sm">{t.title}</Text>}
    <Text size="xs" c="dimmed">{[`${t.repository}#${t.number}`, t.issueType, t.state !== 'Open' && 'closed'].filter(Boolean).join(' · ')} · <Steps stage={t.stage} /> {status(t)}</Text>
  </>
);

type Row = { kind: MissingLinkKind; from: Ticket; to: Ticket; across: boolean; isDismissed: boolean };

function Suggestions({ view, canEdit }: { view: MissingLinks; canEdit: boolean }) {
  const state = useTableState();
  const dismiss = useChange(({ from, to, isDismissed }: { from: number; to: number; isDismissed: boolean }) =>
    unwrap(client.PUT('/api/tickets/missing-links/{one}/{other}', { params: { path: { one: from, other: to } }, body: { isDismissed } })), 'data');
  const withDismissed = state.params.get('dismissed') === '1';
  const tickets = new Map(view.tickets.map((t) => [t.id, t]));
  // The strongest first: a checklist says that one ticket is part of another. Work of two repositories is the easiest to overlook.
  const all = view.links.map(({ kind, from, to, isDismissed }): Row => { const [a, b] = [tickets.get(from)!, tickets.get(to)!]; return { kind, from: a, to: b, across: a.repository !== b.repository, isDismissed }; })
    .sort((a, b) => Number(b.kind === 'Checklist') - Number(a.kind === 'Checklist') || Number(b.across) - Number(a.across) || a.from.title.localeCompare(b.from.title));
  const dismissed = all.filter((r) => r.isDismissed).length;
  const rows = withDismissed ? all : all.filter((r) => !r.isDismissed);
  if (view.tickets.length === 0) return <Empty icon={IconCircleCheck} title="Nothing to suggest">No open ticket names another one without a link.</Empty>;
  const text = (t: Ticket) => [t.title, `${t.repository}#${t.number}`, t.issueType, status(t)];
  const columns: Column<Row>[] = [
    { key: 'ticket', label: 'Ticket', sort: (r) => r.from.title, filter: { type: 'text', text: (r) => text(r.from) }, cell: (r) => <TicketCell ticket={r.from} /> },
    { key: 'why', label: 'Why', sort: (r) => kinds[r.kind], filter: { type: 'choice', values: (r) => [r.kind], options: (['Checklist', 'Mention'] as const).map((value) => ({ value, label: kinds[value] })) }, cell: (r) => <>{kinds[r.kind]}{r.isDismissed && <Text size="xs" c="dimmed">Dismissed</Text>}</> },
    { key: 'other', label: 'Other ticket', sort: (r) => r.to.title, filter: { type: 'text', text: (r) => text(r.to) }, cell: (r) => <TicketCell ticket={r.to} /> },
    { key: 'across', label: 'Repositories', sort: (r) => (r.across ? 'Different' : 'Same'), filter: { type: 'choice', values: (r) => [r.across ? 'different' : 'same'], options: [{ value: 'different', label: 'Different' }, { value: 'same', label: 'Same' }] }, cell: (r) => (r.across ? 'Different' : 'Same') },
    ...(canEdit ? [{ key: 'decide', label: 'Decide', cell: (r: Row) => (
      <Button size="compact-sm" variant="default" disabled={dismiss.isPending} aria-label={`${r.isDismissed ? 'Undo for' : 'Not a link:'} ${r.from.title} and ${r.to.title}`}
        onClick={() => dismiss.mutate({ from: r.from.id, to: r.to.id, isDismissed: !r.isDismissed })}>{r.isDismissed ? 'Undo' : 'Not a link'}</Button>
    ) }] : []),
  ];
  return (
    <>
      {all.length > 0 && (
        <Card withBorder component="section" aria-labelledby="pairs-title">
          <Title order={2} size="h4" id="pairs-title">Tickets that name each other</Title>
          <Text size="sm" c="dimmed" mb="xs">A ticket in a checklist is probably a child of the ticket with that checklist. A mention is often only "see also", and then nothing has to change.{canEdit && ' "Not a link" takes a suggestion off the list for everyone.'}</Text>
          <Group align="flex-end" gap="lg" mb="sm">
            <TextInput label="Search" placeholder="In all details" type="search" w={320} maw="100%" value={state.params.get('q') ?? ''} onChange={(e) => { const { value } = e.currentTarget; state.change((p) => (value ? p.set('q', value) : p.delete('q'))); }} />
            {(dismissed > 0 || withDismissed) && <Checkbox mb={8} checked={withDismissed} label={`Dismissed too (${number(dismissed)})`} onChange={(e) => { const { checked } = e.currentTarget; state.change((p) => (checked ? p.set('dismissed', '1') : p.delete('dismissed'))); }} />}
          </Group>
          {dismiss.error && <ErrorMessage error={dismiss.error} />}
          <DataTable columns={columns} rows={rows} rowKey={(r) => `${r.from.id}-${r.to.id}`} state={state} minWidth={canEdit ? 920 : 820} limit={25} count={{ total: rows.length, one: 'suggestion' }}
            search={(r) => [...text(r.from), ...text(r.to), r.from.project, r.to.project]}
            exported={{ name: 'missing-links', columns: [['Ticket', (r) => r.from.title], ['Ticket number', (r) => path(r.from.url)], ['Ticket status', (r) => status(r.from)], ['Why', (r) => kinds[r.kind]], ['Dismissed', (r) => r.isDismissed],
              ['Other ticket', (r) => r.to.title], ['Other number', (r) => path(r.to.url)], ['Other status', (r) => status(r.to)], ['Different repositories', (r) => r.across], ['Address', (r) => r.from.url], ['Other address', (r) => r.to.url]] }} />
        </Card>
      )}
      {view.similarEpics.length > 0 && (
        <Card withBorder component="section" aria-labelledby="similar-title">
          <Title order={2} size="h4" id="similar-title">Epics that may belong together ({number(view.similarEpics.length)})</Title>
          <Text size="sm" c="dimmed">Open epics without a parent whose titles start the same. They may need one ticket above them, or be the same work twice.</Text>
          {view.similarEpics.map((group) => <List key={group[0]} size="sm" mt="sm" listStyleType="none" spacing={6}>{group.map((id) => <List.Item key={id}><TicketCell ticket={tickets.get(id)!} /></List.Item>)}</List>)}
        </Card>
      )}
      {view.untyped.length > 0 && (
        <Card withBorder component="section" aria-labelledby="untyped-title">
          <Title order={2} size="h4" id="untyped-title">Work as an epic, without the type ({number(view.untyped.length)})</Title>
          <Text size="sm" c="dimmed" mb="sm">They have tickets below them. Give them the type Epic on GitHub if they are one. <Anchor component={Link} to="/tickets" size="sm">See their trees</Anchor></Text>
          <List size="sm" listStyleType="none" spacing={6}>{view.untyped.map((id) => <List.Item key={id}><TicketCell ticket={tickets.get(id)!} /></List.Item>)}</List>
        </Card>
      )}
      <Card withBorder component="section" aria-labelledby="how-title">
        <Title order={2} size="h4" id="how-title" mb="xs">Make the link on GitHub</Title>
        <List size="sm" spacing={4}>
          <List.Item><b>Part of a larger ticket:</b> open the larger ticket and add the other one as an existing sub-issue. A ticket can have only one parent.</List.Item>
          <List.Item><b>Has to wait for another ticket:</b> open the waiting ticket and mark it as blocked by the other one, under Relationships.</List.Item>
          <List.Item><b>Only useful to know:</b> leave it as a mention.</List.Item>
          <List.Item><b>Keep the board clean:</b> GitHub can put a sub-issue on the board of its parent by itself. To prevent that, turn off "Auto-add sub-issues to project" in the workflows of that board first.</List.Item>
        </List>
      </Card>
    </>
  );
}

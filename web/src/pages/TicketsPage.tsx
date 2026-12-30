import { Anchor, Button, Card, Checkbox, Group, Text, TextInput, Title } from '@mantine/core';
import { IconBan, IconBinaryTree } from '@tabler/icons-react';
import { useQuery } from '@tanstack/react-query';
import { useMemo, useState, type ReactNode } from 'react';
import { Link, useSearchParams } from 'react-router';
import { client, unwrap, type Ticket, type TicketStage } from '../api';
import { ancestorsOf, below, byRepository, childrenOf, leavesOf, stages, treeOf, waitsFor, type TicketTree } from '../tickets';
import { Empty, Loaded, Page, number, plural } from '../ui';
import { ViewsMenu } from '../views';

/** The name, and how many of the four steps are filled. */
export const looks: Record<TicketStage, [label: string, steps: number]> = {
  ToDo: ['To do', 0], Development: ['In development', 1], Review: ['In review or test', 2], Delivered: ['Delivered, not done', 3], Done: ['Done', 4],
  Waiting: ['Waiting', 1], Blocked: ['Blocked', 1], Excluded: ['Does not count', 0], Unknown: ['Status without a meaning', 0], NoBoard: ['Not on a board', 0],
};
export const shortName = (t: Ticket) => `${t.repository?.split('/').at(-1) ?? ''}#${t.number}`;
const shown = 6;

export const Steps = ({ stage }: { stage: TicketStage }) => <span className="ticket-steps" data-stage={stage} aria-hidden>{[1, 2, 3, 4].map((i) => <i key={i} data-filled={i <= looks[stage][1] || undefined} />)}</span>;
/** @param also Stages that are only explained where they occur. */
export const Legend = ({ also = [] }: { also?: TicketStage[] }) => (
  <Group gap="md" className="ticket-legend">
    {(['ToDo', 'Development', 'Review', 'Delivered', 'Done', ...also] as const).map((s) => <span key={s}><Steps stage={s} /> {looks[s][0]}</span>)}
  </Group>
);

export function TicketsPage() {
  const query = useQuery({ queryKey: ['data', 'tickets'], queryFn: () => unwrap(client.GET('/api/tickets')) });
  return (
    <Page title="Ticket tree" actions={<ViewsMenu />} description="How tickets belong together: a higher ticket with the tickets below it, per repository. The links and their changes come from GitHub.">
      <Loaded query={query}>{(tickets) => (tickets.length === 0
        ? <Empty icon={IconBinaryTree} title="No linked tickets yet">Make one ticket the sub-issue of another on GitHub. It appears here after the next synchronisation.</Empty>
        : <Trees tickets={tickets} />)}</Loaded>
    </Page>
  );
}

function Trees({ tickets }: { tickets: Ticket[] }) {
  const tree = useMemo(() => treeOf(tickets), [tickets]);
  const [params] = useSearchParams();
  const asked = params.get('ticket');
  const ticket = tree.byId.get(Number(asked));
  if (asked === null) return <Overview tree={tree} />;
  return ticket ? <Tree key={ticket.id} tree={tree} ticket={ticket} /> : <Empty icon={IconBinaryTree} title="Ticket not found">It has no links any more, or you may not see it. <Anchor component={Link} to="?">Show all trees</Anchor></Empty>;
}

/** A card of a ticket. With tickets below it, it opens their tree. */
function TicketCard({ tree, ticket: t, to, isCurrent, isTop, withRepository }: { tree: TicketTree; ticket: Ticket; to: string; isCurrent?: boolean; isTop?: boolean; withRepository?: boolean }) {
  const leaves = tree.children.has(t.id) ? leavesOf(tree, t.id) : [], waiting = waitsFor(tree, t);
  return (
    <Link className="ticket-card" to={to} data-stage={t.stage} data-top={isTop || undefined} aria-current={isCurrent || undefined}>
      <span className="ticket-title">{t.title}</span>
      <span className="ticket-line">
        {t.issueType && <span className="map-tag">{t.issueType}</span>}
        <span>{withRepository ? shortName(t) : `#${t.number}`}</span>
        <span><Steps stage={t.stage} /> {t.status ?? looks[t.stage][0]}</span>
        {t.state !== 'Open' && t.stage !== 'Done' && <span>closed</span>}
        {waiting.length > 0 && <span className="ticket-waits"><IconBan size={13} aria-hidden /> waits for {waiting.length === 1 ? shortName(waiting[0]!) : plural(waiting.length, 'ticket')}</span>}
        {leaves.length > 0 && <span>{number(leaves.filter((l) => l.stage === 'Done').length)} of {number(leaves.length)} done</span>}
      </span>
      {leaves.length > 0 && (
        <span className="ticket-bar" aria-hidden>
          {stages.map((s) => [s, leaves.filter((l) => l.stage === s).length] as const).filter(([, n]) => n > 0).map(([s, n]) => <i key={s} data-stage={s} style={{ flex: n }} title={`${looks[s][0]}: ${number(n)}`} />)}
        </span>
      )}
    </Link>
  );
}

const levels = ['Objective', 'Initiative', 'Epic'];

function Overview({ tree }: { tree: TicketTree }) {
  const [params, setParams] = useSearchParams();
  const q = params.get('q') ?? '', withClosed = params.get('closed') === '1';
  const change = (key: string, value: string) => setParams((old) => { const next = new URLSearchParams(old); if (value) next.set(key, value); else next.delete(key); return next; }, { replace: true });
  const words = q.toLowerCase().split(/\s+/).filter(Boolean);
  const matches = (t: Ticket) => { const text = [t.title, t.repository, `#${t.number}`, t.status, t.issueType, t.project].join(' ').toLowerCase(); return words.every((w) => text.includes(w)); };
  const roots = useMemo(() => [...tree.byId.values()].filter((t) => t.parentId === null && tree.children.has(t.id))
    .map((t) => ({ t, below: below(tree, t.id) })).sort((a, b) => b.below.length - a.below.length || a.t.title.localeCompare(b.t.title)), [tree]);
  const found = roots.filter(({ t, below }) => words.length === 0 || matches(t) || below.some(matches));
  const visible = found.filter(({ t }) => withClosed || t.state === 'Open');
  const sections = [...levels.map((l) => [`${l}s`, visible.filter(({ t }) => t.issueType === l)] as const), ['Other tickets with tickets below them', visible.filter(({ t }) => !levels.includes(t.issueType ?? ''))] as const].filter(([, list]) => list.length > 0);
  return (
    <>
      <Group gap="lg">
        <TextInput type="search" aria-label="Find a ticket" placeholder="Find a ticket, also inside the trees" w={320} value={q} onChange={(e) => change('q', e.currentTarget.value)} />
        <Checkbox checked={withClosed} onChange={(e) => change('closed', e.currentTarget.checked ? '1' : '')} label={`Closed ones too (${number(found.filter(({ t }) => t.state !== 'Open').length)})`} />
      </Group>
      <Legend />
      {visible.length === 0 && <Empty icon={IconBinaryTree} title="Nothing found">{words.length > 0 ? 'Change the search, or also show closed ones.' : 'All trees belong to closed tickets.'}</Empty>}
      {sections.map(([title, list]) => (
        <section key={title} aria-label={title}>
          <Title order={2} size="h4" mb="xs">{title} ({number(list.length)})</Title>
          {title.startsWith('Other') && <Text size="sm" c="dimmed" mb="xs">They work as an epic, but do not have that type on GitHub.</Text>}
          <div className="ticket-roots">{list.map(({ t }) => <TicketCard key={t.id} tree={tree} ticket={t} to={`?ticket=${t.id}`} withRepository />)}</div>
        </section>
      ))}
    </>
  );
}

/** The timeline of the whole tree that this ticket is in. */
function timelineOf(tree: TicketTree, ticket: Ticket) {
  const root = tree.children.has(ticket.id) ? ticket : (ancestorsOf(tree, ticket)[0] ?? ticket);
  return `/timeline?ticket=${root.id}${root === ticket ? '' : `&detail=${ticket.id}`}`;
}

function Tree({ tree, ticket }: { tree: TicketTree; ticket: Ticket }) {
  const [params] = useSearchParams();
  const selected = tree.byId.get(Number(params.get('detail'))) ?? ticket;
  const children = childrenOf(tree, ticket.id);
  const branches = children.filter((c) => tree.children.has(c.id)), rest = children.filter((c) => !tree.children.has(c.id));
  const card = (t: Ticket, withRepository = false) => (
    <TicketCard key={t.id} tree={tree} ticket={t} withRepository={withRepository} isCurrent={t.id === selected.id} to={tree.children.has(t.id) ? `?ticket=${t.id}` : `?ticket=${ticket.id}&detail=${t.id}`} />
  );
  const groups = (tickets: Ticket[]) => byRepository(tickets).map(([name, list]) => <Cluster key={name} name={name} tickets={list} card={card} selected={selected.id} />);
  return (
    <>
      <Group gap="xs" component="nav" aria-label="Above this ticket">
        <Button component={Link} to="?" variant="default" size="compact-md">All trees</Button>
        {ancestorsOf(tree, ticket).map((a) => <Group key={a.id} gap="xs" wrap="nowrap" miw={0}><span aria-hidden>›</span><Anchor component={Link} to={`?ticket=${a.id}`} className="map-title">{a.title}</Anchor></Group>)}
      </Group>
      <Legend />
      <div className="map-grid">
        <section aria-label="Tree" className="ticket-scroll">
          <div className="ticket-top"><TicketCard tree={tree} ticket={ticket} to={`?ticket=${ticket.id}`} isCurrent={selected.id === ticket.id} isTop withRepository /></div>
          {children.length === 0 ? <Text ta="center" c="dimmed" mt="md">No tickets below this one.</Text> : <>
            <div className="ticket-stem" />
            <div className="ticket-columns">
              {branches.map((b) => <div key={b.id} className="ticket-column">{card(b, true)}<div className="ticket-stem" />{groups(childrenOf(tree, b.id).filter((c) => c.id !== ticket.id))}</div>)}
              {groups(rest).map((g) => <div key={g.key} className="ticket-column">{g}</div>)}
            </div>
          </>}
        </section>
        <Card withBorder component="section" className="map-panel" aria-label="Details"><Details key={selected.id} tree={tree} ticket={selected} links={<Anchor size="sm" component={Link} to={timelineOf(tree, selected)}>Timeline</Anchor>} /></Card>
      </div>
    </>
  );
}

function Cluster({ name, tickets, card, selected }: { name: string; tickets: Ticket[]; card: (t: Ticket) => ReactNode; selected: number }) {
  // A selected ticket further down the list has to be visible.
  const [all, setAll] = useState(() => tickets.findIndex((t) => t.id === selected) >= shown);
  return (
    <div className="ticket-group" role="group" aria-label={name}>
      <Text size="sm" fw={600} className="map-title">{name}</Text>
      {(all ? tickets : tickets.slice(0, shown)).map((t) => card(t))}
      {tickets.length > shown && <Button variant="subtle" size="compact-sm" onClick={() => setAll(!all)}>{all ? 'Show fewer' : `Show ${number(tickets.length - shown)} more`}</Button>}
    </div>
  );
}

/** @param to Where the names of other tickets lead. */
export function Details({ tree, ticket: t, to = (x) => `?ticket=${x.id}`, links, children }: { tree: TicketTree; ticket: Ticket; to?: (ticket: Ticket) => string; links?: ReactNode; children?: ReactNode }) {
  const parent = tree.byId.get(t.parentId ?? 0);
  const list = (title: string, tickets: Ticket[]) => tickets.length > 0 && (
    <>
      <Title order={3} size="h6" mt="md" mb={4}>{title}</Title>
      {tickets.map((x) => <div key={x.id} className="map-entry"><Anchor component={Link} to={to(x)}>{x.title}</Anchor><Text size="xs" c="dimmed">{shortName(x)} · {x.status ?? looks[x.stage][0]}{x.state !== 'Open' && x.stage !== 'Done' ? ' · closed' : ''}</Text></div>)}
    </>
  );
  return (
    <>
      <Title order={2} size="h4" className="map-title">{t.title}</Title>
      <Text size="xs" c="dimmed">{[t.repository && `${t.repository}#${t.number}`, t.issueType, t.isPrivate && 'private', t.state !== 'Open' && 'closed'].filter(Boolean).join(' · ')}</Text>
      <Text size="sm" mt="xs"><Steps stage={t.stage} /> {looks[t.stage][0]}</Text>
      {t.project && <Text size="sm">{t.status ? <>In <b>{t.status}</b> on </> : 'On '}<Anchor component={Link} to={`/projects/${t.projectId}`}>{t.project}</Anchor></Text>}
      {children}
      <Group gap="sm" mt="xs">
        {links}
        {t.projectId !== null && <Anchor size="sm" component={Link} to={`/items/${t.id}`}>History</Anchor>}
        {t.url && <Anchor size="sm" href={t.url} target="_blank" rel="noreferrer">GitHub</Anchor>}
      </Group>
      {list('Part of', parent ? [parent] : [])}
      {list('Waits for', t.blockedBy.map((id) => tree.byId.get(id)).filter((b) => b !== undefined))}
      {list('Other tickets wait for this one', tree.blocks.get(t.id) ?? [])}
    </>
  );
}

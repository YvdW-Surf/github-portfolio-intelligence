import { ActionIcon, Anchor, Button, Card, Checkbox, Group, NativeSelect, SegmentedControl, Select, Text, VisuallyHidden } from '@mantine/core';
import { useDebouncedValue, useElementSize } from '@mantine/hooks';
import { IconBan, IconChevronLeft, IconChevronRight, IconTimeline, IconX } from '@tabler/icons-react';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { useMemo, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { client, unwrap, type Timeline } from '../api';
import { ancestorsOf, treeOf, waitsFor } from '../tickets';
import { arrowPath, columnsOf, describe, headHeight, rowHeight, rowsOf, scales, spanOf, weekNumber, type Bar, type Scale, type Which } from '../timeline';
import { Empty, Loaded, Page, formatDate, plural } from '../ui';
import { ViewsMenu } from '../views';
import { Details, Legend, Steps, looks, shortName } from './TicketsPage';

const numbers = (params: URLSearchParams, key: string) => params.getAll(key).map(Number).filter(Number.isSafeInteger);

export function TimelinePage() {
  const [params] = useSearchParams();
  // A ticket from the address too, so that a link to one without other links works.
  const others = [...new Set([...numbers(params, 'add'), ...numbers(params, 'ticket')])].sort((a, b) => a - b);
  const query = useQuery({ queryKey: ['data', 'timeline', ...others], queryFn: () => unwrap(client.GET('/api/tickets/timeline', { params: { query: { add: others } } })), placeholderData: keepPreviousData });
  return (
    <Page title="Ticket timeline" actions={<ViewsMenu />} description="When the work on tickets started and ended, from their moves on the boards. An arrow goes from a ticket to the one that waits for it.">
      <Loaded query={query}>{(view) => <Chart view={view} />}</Loaded>
    </Page>
  );
}

function Chart({ view }: { view: Timeline }) {
  const [params, setParams] = useSearchParams();
  const [now] = useState(() => Date.now());
  const lane = useElementSize();
  const tree = useMemo(() => treeOf(view.tickets), [view]);
  const times = useMemo(() => new Map(view.times.map((t) => [t.id, t])), [view]);
  const get = (key: string) => params.get(key);
  const edit = (change: (p: URLSearchParams) => void) => { const next = new URLSearchParams(params); change(next); return next; };
  const change = (how: (p: URLSearchParams) => void) => setParams(edit(how), { replace: true });
  const put = (p: URLSearchParams, key: string, value: string | null) => (value ? p.set(key, value) : p.delete(key));

  const scale: Scale = get('scale') === 'week' || get('scale') === 'quarter' ? (get('scale') as Scale) : 'month';
  const offset = Math.max(-200, Math.min(200, Math.trunc(Number(get('at'))) || 0));
  const root = tree.byId.get(Number(get('ticket')));
  const which: Which = root ? { root: root.id } : get('show') === 'waiting' ? 'waiting' : get('show') === 'chosen' ? 'chosen' : 'open';
  const [added, without, onlyStarted] = [numbers(params, 'add'), numbers(params, 'without'), get('started') === '1'];
  const spans = useMemo(() => new Map(view.tickets.map((t) => [t.id, spanOf(tree, times, t.id)])), [view, tree, times]);
  const all = rowsOf(tree, times, which, added, without);
  const rows = all.filter((r) => !onlyStarted || spans.get(r.ticket.id));
  const selected = tree.byId.get(Number(get('detail'))) ?? root;

  const columns = columnsOf(now, scale, offset);
  const [first, last] = [columns[0]!.getTime(), columns.at(-1)!.getTime()];
  const x = (moment: number) => ((moment - first) / (last - first)) * 100;
  const inside = (percent: number) => percent >= 0 && percent <= 100;
  const today = x(now);
  /** Where a ticket is on its row, in percent. A ticket that did not start stands at today, because its dates are not known. */
  const bars = rows.map(({ ticket }): Bar | null => {
    const span = spans.get(ticket.id);
    if (span) return { from: x(span.from), to: x(span.to ?? now), isDated: true };
    return ticket.state === 'Open' ? { from: today, to: today + 5, isDated: false } : null;
  });
  /** A box for a ticket without dates only means something next to today. */
  const isShown = (bar: Bar) => bar.isDated || inside(today);
  const index = new Map(rows.map((r, i) => [r.ticket.id, i]));
  const arrows = rows.flatMap(({ ticket }, to) => ticket.blockedBy.flatMap((id) => {
    const from = index.get(id), [a, b] = [bars[from ?? -1], bars[to]];
    const path = from !== undefined && a && b && isShown(a) && isShown(b) ? arrowPath(a, b, lane.width, from, to) : null;
    if (!path) return [];
    return [{ key: `${id}-${ticket.id}`, path, isOpen: waitsFor(tree, ticket).some((w) => w.id === id), isFaded: selected !== undefined && selected.id !== id && selected.id !== ticket.id }];
  }));

  const roots = [...tree.byId.values()].filter((t) => t.parentId === null && t.state === 'Open' && tree.children.has(t.id)).sort((a, b) => a.title.localeCompare(b.title));
  const choose = (value: string) => change((p) => {
    for (const key of ['ticket', 'show', 'detail', 'without', 'at']) p.delete(key);
    if (/^\d+$/.test(value)) p.set('ticket', value); else put(p, 'show', value);
  });
  const above = root ? ancestorsOf(tree, root)[0] : undefined;
  return (
    <>
      <Group gap="sm" align="flex-end">
        <NativeSelect label="Tickets" maw={360} value={root ? String(root.id) : which === 'open' ? '' : (which as string)} onChange={(e) => choose(e.currentTarget.value)}>
          <option value="">All open trees</option>
          <option value="waiting">Tickets that wait for each other</option>
          <option value="chosen">Only tickets that I add</option>
          {root && !roots.includes(root) && <option value={root.id}>{root.title}</option>}
          <optgroup label="One tree">{roots.map((t) => <option key={t.id} value={t.id}>{t.title}</option>)}</optgroup>
        </NativeSelect>
        <AddTicket isThere={(id) => index.has(id)} add={(id) => change((p) => { const kept = numbers(p, 'without').filter((w) => w !== id); p.delete('without'); kept.forEach((w) => p.append('without', String(w))); if (!added.includes(id)) p.append('add', String(id)); p.set('detail', String(id)); })} />
        <SegmentedControl aria-label="Scale" value={scale} onChange={(value) => change((p) => { put(p, 'scale', value === 'month' ? null : value); p.delete('at'); })} data={Object.entries(scales).map(([value, { label }]) => ({ value, label }))} />
        <Group gap={4}>
          <ActionIcon variant="default" size="lg" aria-label="Earlier" onClick={() => change((p) => put(p, 'at', String(offset - 1)))}><IconChevronLeft size={18} aria-hidden /></ActionIcon>
          <Button variant="default" onClick={() => change((p) => p.delete('at'))}>Today</Button>
          <ActionIcon variant="default" size="lg" aria-label="Later" onClick={() => change((p) => put(p, 'at', String(offset + 1)))}><IconChevronRight size={18} aria-hidden /></ActionIcon>
        </Group>
      </Group>
      <Group gap="lg">
        <Checkbox checked={onlyStarted} onChange={(e) => { const { checked } = e.currentTarget; change((p) => put(p, 'started', checked ? '1' : null)); }} label="Hide tickets without dates" />
        {without.length > 0 && <Button variant="subtle" size="compact-sm" onClick={() => change((p) => p.delete('without'))}>Put back {plural(without.length, 'ticket')}</Button>}
        {above && <Anchor size="sm" component={Link} to={`?${edit((p) => { p.set('ticket', String(above.id)); p.delete('detail'); })}`}>Whole tree: {above.title}</Anchor>}
      </Group>
      <Group gap="md" className="ticket-legend"><Legend also={(['Waiting', 'Blocked'] as const).filter((s) => rows.some((r) => r.ticket.stage === s))} /><span><i className="time-due time-key" /> Due date of the milestone</span><span><i className="time-bar time-key" data-undated /> Open, without dates</span></Group>
      <div className="map-grid">
        <section aria-label="Timeline" className="time-scroll">
          <div className="time">
            <div className="time-row time-head">
              <span className="time-name">{plural(rows.length, 'ticket')}</span>
              <span className="time-lane" ref={lane.ref}>
                {columns.slice(0, -1).map((c, i) => <span key={c.getTime()} className="time-column" style={{ left: `${x(c.getTime())}%`, width: `${x(columns[i + 1]!.getTime()) - x(c.getTime())}%` }}><Column start={c} scale={scale} /></span>)}
              </span>
            </div>
            {rows.length === 0 && <Empty icon={IconTimeline} title="No tickets here">{which === 'chosen' ? 'Add tickets by their name or number.' : all.length > 0 ? 'None of these tickets has dates yet.' : 'Choose other tickets, or add some by their name or number.'}</Empty>}
            <ul className="time-list">{rows.map(({ ticket: t, depth }, i) => {
              const bar = bars[i], span = spans.get(t.id) ?? null, due = times.get(t.id)?.dueOn, text = describe(span), waiting = waitsFor(tree, t);
              // A date without a time is that day for everyone.
              const dueAt = due ? x(new Date(`${due}T12:00:00`).getTime()) : null;
              return (
                <li key={t.id} className="time-row" data-stage={t.stage} aria-current={t.id === selected?.id || undefined}>
                  <span className="time-name" style={{ paddingLeft: 8 + depth * 14 }}>
                    <Steps stage={t.stage} />
                    <Link to={`?${edit((p) => p.set('detail', String(t.id)))}`} data-parent={tree.children.has(t.id) || undefined} title={`${shortName(t)} ${t.title}`}>{t.title}</Link>
                    {waiting.length > 0 && <span className="ticket-waits" title={`Waits for ${waiting.map(shortName).join(', ')}`}><IconBan size={14} aria-hidden /><VisuallyHidden>waits for {waiting.map(shortName).join(', ')}</VisuallyHidden></span>}
                    <ActionIcon size="xs" variant="subtle" color="gray" aria-label={`Remove ${t.title}`} onClick={() => change((p) => {
                      const kept = added.filter((a) => a !== t.id);
                      p.delete('add'); kept.forEach((a) => p.append('add', String(a)));
                      if (which !== 'chosen') p.append('without', String(t.id));
                    })}><IconX size={12} aria-hidden /></ActionIcon>
                  </span>
                  <span className="time-lane">
                    <VisuallyHidden>{looks[t.stage][0]}. {text}{due && `. Milestone due ${formatDate(due)}`}</VisuallyHidden>
                    {columns.slice(1, -1).map((c) => <i key={c.getTime()} className="time-line" style={{ left: `${x(c.getTime())}%` }} />)}
                    {inside(today) && <i className="time-now" style={{ left: `${today}%` }} />}
                    {bar && bar.to >= 0 && bar.from <= 100 && isShown(bar) && (
                      <i className="time-bar" title={`${t.title}: ${looks[t.stage][0]}. ${bar.isDated ? text : 'Open, without dates'}`} data-undated={!bar.isDated || undefined} data-parent={tree.children.has(t.id) || undefined}
                        data-running={span?.to === null || undefined} data-cut={bar.from < 0 || undefined} data-early={(span && !span.fromIsKnown) || undefined} style={{ left: `${Math.max(0, bar.from)}%`, width: `${Math.min(100, bar.to) - Math.max(0, bar.from)}%` }} />
                    )}
                    {bar?.isDated && bar.to < 0 && <span className="time-outside" data-side="left" aria-hidden>‹ {formatDate(new Date(span!.to ?? now).toISOString())}</span>}
                    {bar?.isDated && bar.from > 100 && <span className="time-outside" data-side="right" aria-hidden>{formatDate(new Date(span!.from).toISOString())} ›</span>}
                    {dueAt !== null && inside(dueAt) && <i className="time-due" style={{ left: `${dueAt}%` }} title={`Milestone due ${formatDate(due!)}`} />}
                  </span>
                </li>
              );
            })}</ul>
            {arrows.length > 0 && (
              <svg className="time-arrows" width={lane.width} height={headHeight + rows.length * rowHeight} aria-hidden>
                <defs>{['open', 'past'].map((k) => <marker key={k} id={`arrow-${k}`} viewBox="0 0 8 8" refX="7" refY="4" markerWidth="7" markerHeight="7" orient="auto"><path data-kind={k} d="M0 0L8 4L0 8z" /></marker>)}</defs>
                {arrows.map((a) => { const kind = a.isOpen ? 'open' : 'past'; return <path key={a.key} d={a.path} data-kind={kind} opacity={a.isFaded ? 0.35 : undefined} markerEnd={`url(#arrow-${kind})`} />; })}
              </svg>
            )}
          </div>
        </section>
        <Card withBorder component="section" className="map-panel" aria-label="Details">
          {selected
            ? <Details key={selected.id} tree={tree} ticket={selected} to={(t) => `?${edit((p) => p.set('detail', String(t.id)))}`} links={(tree.children.has(selected.id) || selected.parentId !== null) && <Anchor size="sm" component={Link} to={`/tickets?ticket=${selected.id}`}>Tree</Anchor>}>
                <Text size="sm">{describe(spans.get(selected.id) ?? null)}{tree.children.has(selected.id) && ' (with the tickets below it)'}</Text>
                {times.get(selected.id)?.dueOn && <Text size="sm">Milestone due {formatDate(times.get(selected.id)!.dueOn!)}</Text>}
              </Details>
            : <Text size="sm">Select a ticket for its dates and links.</Text>}
        </Card>
      </div>
    </>
  );
}

function Column({ start, scale }: { start: Date; scale: Scale }) {
  if (scale === 'quarter') return <>Q{start.getMonth() / 3 + 1} {start.getFullYear()}</>;
  if (scale === 'month') return <>{start.toLocaleString(undefined, { month: 'short' })}<small>{start.getFullYear()}</small></>;
  return <>Week {weekNumber(start)}<small>{start.toLocaleString(undefined, { day: 'numeric', month: 'short' })}</small></>;
}

/** Finds any ticket on the server, also one without links. */
function AddTicket({ isThere, add }: { isThere: (id: number) => boolean; add: (id: number) => void }) {
  const [text, setText] = useState('');
  const [q] = useDebouncedValue(text.trim(), 250);
  const found = useQuery({ queryKey: ['data', 'find-ticket', q], queryFn: () => unwrap(client.GET('/api/tickets/find', { params: { query: { q } } })), enabled: q.length > 1, placeholderData: keepPreviousData });
  const options = q.length > 1 ? (found.data ?? []).map((t) => ({ value: String(t.id), label: `${t.repository?.split('/').at(-1) ?? ''}#${t.number} ${t.title}${t.state === 'Open' ? '' : ' (closed)'}`, disabled: isThere(t.id) })) : [];
  return (
    <Select label="Add a ticket" placeholder="Name or number" w={280} searchable value={null} searchValue={text} onSearchChange={setText} data={options} filter={({ options: all }) => all}
      nothingFoundMessage={q.length < 2 ? 'Type at least two letters' : found.isFetching ? 'Searching…' : found.error ? 'The search failed. Try again.' : 'No ticket found'}
      comboboxProps={{ width: 420, position: 'bottom-start' }} onChange={(value) => { if (value) { add(Number(value)); setText(''); } }} />
  );
}

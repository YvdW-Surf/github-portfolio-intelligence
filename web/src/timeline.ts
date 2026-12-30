import type { Ticket, TicketEnd, TicketTime } from './api';
import { below, childrenOf, type TicketTree } from './tickets';
import { formatDate } from './ui';

export type Scale = 'week' | 'month' | 'quarter';
/** How many columns fit, and how many of them Earlier and Later move. */
export const scales: Record<Scale, { label: string; columns: number; step: number }> = {
  week: { label: 'Weeks', columns: 12, step: 4 }, month: { label: 'Months', columns: 9, step: 3 }, quarter: { label: 'Quarters', columns: 8, step: 2 },
};

/** The first day of a column, in the time of the reader. */
export function columnStart(moment: number, scale: Scale, plus = 0): Date {
  const d = new Date(moment), [year, month, day] = [d.getFullYear(), d.getMonth(), d.getDate()];
  if (scale === 'week') return new Date(year, month, day - ((d.getDay() + 6) % 7) + plus * 7);
  return scale === 'month' ? new Date(year, month + plus, 1) : new Date(year, month - (month % 3) + plus * 3, 1);
}

/** The starts of the columns and the end of the last one. Today is at two thirds, because most is known about the past. */
export function columnsOf(now: number, scale: Scale, offset: number): Date[] {
  const { columns, step } = scales[scale];
  return Array.from({ length: columns + 1 }, (_, i) => columnStart(now, scale, i + offset * step - Math.round(columns * 0.7)));
}

/** ISO week: the week with the first Thursday of the year is week 1. */
export function weekNumber(day: Date): number {
  const thursday = Date.UTC(day.getFullYear(), day.getMonth(), day.getDate() + 3 - ((day.getDay() + 6) % 7));
  return Math.floor((thursday - Date.UTC(new Date(thursday).getUTCFullYear(), 0, 1)) / (7 * 86_400_000)) + 1;
}

/** @param to Empty while there is work in progress. */
export type Span = { from: number; fromIsKnown: boolean; to: number | null; toIsKnown: boolean; end: TicketEnd | null };

function own(time: TicketTime | undefined): Span | null {
  const [from, to] = [time?.startedAt, time?.endedAt].map((x) => (x ? Date.parse(x) : null)) as [number | null, number | null];
  if (!time || (from === null && to === null)) return null;
  return { from: from ?? to!, fromIsKnown: from === null ? time.endIsKnown : time.startIsKnown, to, toIsKnown: time.endIsKnown, end: time.end };
}

/** When there was work on a ticket. For one with tickets below it: from the first start below it to the last end. */
export function spanOf(tree: TicketTree, times: Map<number, TicketTime>, id: number): Span | null {
  const self = own(times.get(id));
  const parts = [self, ...below(tree, id).map((t) => own(times.get(t.id)))].filter((s) => s !== null);
  if (parts.length < 2 && self) return self;
  if (parts.length === 0) return null;
  const first = parts.reduce((a, b) => (b.from < a.from ? b : a));
  const start = { from: first.from, fromIsKnown: first.fromIsKnown };
  if (self && (self.end === 'Done' || self.end === 'Closed')) return { ...start, to: Math.max(self.to!, first.from), toIsKnown: self.toIsKnown, end: self.end };
  if (parts.some((s) => s.to === null)) return { ...start, to: null, toIsKnown: false, end: null };
  const last = parts.reduce((a, b) => (b.to! > a.to! ? b : a));
  return { ...start, to: last.to, toIsKnown: last.toIsKnown, end: 'Paused' };
}

const day = (moment: number, isKnown: boolean) => `${isKnown ? '' : 'on or before '}${formatDate(new Date(moment).toISOString())}`;

export function describe(span: Span | null): string {
  if (!span) return 'Not started, or no dates known';
  const until = span.to === null ? 'in progress' : `${{ Done: 'done', Closed: 'closed', Paused: 'not in progress since' }[span.end!]} ${day(span.to, span.toIsKnown)}`;
  const text = span.from === span.to ? until : `Started ${day(span.from, span.fromIsKnown)}, ${until}`;
  return text[0]!.toUpperCase() + text.slice(1);
}

export type Row = { ticket: Ticket; depth: number };
export type Which = { root: number } | 'open' | 'waiting' | 'chosen';

/** The tickets of a timeline, in the order of their start; a child always comes below its parent. */
export function rowsOf(tree: TicketTree, times: Map<number, TicketTime>, which: Which, added: number[], without: number[]): Row[] {
  const rows: Row[] = [], seen = new Set<number>();
  const start = (t: Ticket) => spanOf(tree, times, t.id)?.from ?? Infinity;
  const sorted = (tickets: Ticket[]) => tickets.map((t) => [t, start(t)] as const).sort(([a, x], [b, y]) => (x === y ? a.title.localeCompare(b.title) : x - y)).map(([t]) => t);
  const add = (ticket: Ticket | undefined, depth = 0) => { if (ticket && !seen.has(ticket.id)) { seen.add(ticket.id); rows.push({ ticket, depth }); return true; } return false; };
  const all = [...tree.byId.values()];
  if (which === 'open') sorted(all.filter((t) => t.parentId === null && t.state === 'Open' && tree.children.has(t.id))).forEach((t) => add(t));
  else if (which === 'waiting')
    for (const t of sorted(all.filter((x) => x.blockedBy.some((id) => x.state === 'Open' || tree.byId.get(id)?.state === 'Open')))) { t.blockedBy.forEach((id) => add(tree.byId.get(id))); add(t); }
  else if (which !== 'chosen') {
    const walk = (t: Ticket | undefined, depth: number) => { if (add(t, depth)) sorted(childrenOf(tree, t!.id)).forEach((c) => walk(c, depth + 1)); };
    walk(tree.byId.get(which.root), 0);
  }
  added.forEach((id) => add(tree.byId.get(id)));
  return rows.filter((r) => !without.includes(r.ticket.id));
}

/** The heights that the styles use. */
export const [headHeight, rowHeight] = [44, 36];
/** Where a bar is on its row, in percent of the visible period. */
export type Bar = { from: number; to: number; isDated: boolean };

/** The line from the end of one bar to the start of another. What lies outside the period is drawn at its edge. */
export function arrowPath(a: Bar, b: Bar, width: number, fromRow: number, toRow: number): string | null {
  // Nothing to see when both ends are on the same side.
  if (width === 0 || (a.to < 0 && b.from < 0) || (a.to > 100 && b.from > 100)) return null;
  const edge = 16;
  const [x1, x2] = [Math.max(0, Math.min(width - edge, (a.to * width) / 100)), Math.max(edge, Math.min(width - 2, (b.from * width) / 100))];
  const [y1, y2] = [fromRow, toRow].map((r) => headHeight + (r + 0.5) * rowHeight) as [number, number];
  // Straight on when there is room. Otherwise around the start of the bar, between the two rows.
  if (x2 > x1 + 18) return `M${x1} ${y1}h9V${y2}H${x2}`;
  return `M${x1} ${y1}h9V${y2 + (y2 > y1 ? -0.5 : 0.5) * rowHeight}H${x2 - 11}V${y2}H${x2}`;
}

import { expect, test } from 'vitest';
import type { Ticket, TicketTime } from './api';
import { treeOf } from './tickets';
import { arrowPath, columnStart, columnsOf, describe, rowsOf, spanOf, weekNumber } from './timeline';

const ticket = (id: number, parentId: number | null = null, rest: Partial<Ticket> = {}): Ticket =>
  ({ id, title: `Ticket ${id}`, url: null, repository: 'acme/api', number: id, isPrivate: false, state: 'Open', issueType: null, projectId: 1, project: 'Roadmap', status: 'To do', stage: 'ToDo', parentId, blockedBy: [], ...rest });
const at = (day: string) => new Date(`${day}T12:00:00`).getTime();
const time = (id: number, from: string | null, to: string | null = null, end: TicketTime['end'] = to ? 'Done' : null, known = true): TicketTime =>
  ({ id, startedAt: from && new Date(at(from)).toISOString(), startIsKnown: known, endedAt: to && new Date(at(to)).toISOString(), endIsKnown: to !== null, end, dueOn: null });
const map = (...times: TicketTime[]) => new Map(times.map((t) => [t.id, t]));

test('columns start on the first day of a week, month or quarter, also over a year', () => {
  const day = (d: Date) => [d.getFullYear(), d.getMonth() + 1, d.getDate(), d.getHours()];
  expect(day(columnStart(at('2027-01-03'), 'week'))).toEqual([2026, 12, 28, 0]);
  expect(day(columnStart(at('2026-12-28'), 'week', 1))).toEqual([2027, 1, 4, 0]);
  // Over the change to summer time.
  expect(day(columnStart(at('2026-03-25'), 'week', 1))).toEqual([2026, 3, 30, 0]);
  expect(day(columnStart(at('2026-12-31'), 'month', 2))).toEqual([2027, 2, 1, 0]);
  expect(day(columnStart(at('2026-12-31'), 'quarter', -1))).toEqual([2026, 7, 1, 0]);
  expect([at('2026-12-28'), at('2027-01-03'), at('2027-01-04'), at('2026-01-01'), at('2025-12-28')].map((d) => weekNumber(new Date(d)))).toEqual([53, 53, 1, 1, 52]);
  for (const scale of ['week', 'month', 'quarter'] as const) {
    const now = at('2026-12-30'), columns = columnsOf(now, scale, 0).map(Number);
    expect(columns[0]! < now && now < columns.at(-1)!).toBe(true);
    // Later moves on without a gap.
    expect(columns).toContain(Number(columnsOf(now, scale, 1)[0]));
  }
});

test('a ticket spans the work below it, and runs while something runs', () => {
  const tree = treeOf([ticket(1), ticket(2, 1), ticket(3, 1), ticket(4, 3), ticket(5)]);
  const run = map(time(1, null), time(2, '2026-10-05', '2026-10-20'), time(3, null), time(4, '2026-09-01', null, null, false), time(5, null));
  expect(spanOf(tree, run, 1)).toMatchObject({ from: at('2026-09-01'), fromIsKnown: false, to: null });
  const over = map(time(2, '2026-10-05', '2026-10-20'), time(4, '2026-09-01', '2026-11-02'));
  expect(spanOf(tree, over, 1)).toMatchObject({ from: at('2026-09-01'), to: at('2026-11-02'), end: 'Paused' });
  // Its own end counts when it has one.
  expect(spanOf(tree, map(time(1, null, '2026-12-01'), ...over.values()), 1)).toMatchObject({ to: at('2026-12-01'), end: 'Done' });
  expect(spanOf(tree, run, 5)).toBeNull();
});

test('the words say what is not known', () => {
  const tree = treeOf([ticket(1)]);
  const words = (t: TicketTime) => describe(spanOf(tree, map(t), 1));
  expect(words(time(1, '2026-10-05'))).toMatch(/^Started (?!on or before).*, in progress$/);
  expect(words(time(1, '2026-10-05', '2026-10-09', 'Paused', false))).toMatch(/^Started on or before .*, not in progress since /);
  expect(words(time(1, null, '2026-10-09', 'Closed'))).toMatch(/^Closed (?!on or before)/);
  expect(words(time(1, null))).toBe('Not started, or no dates known');
});

test('children follow their parent in the order of their start; added tickets come last and removed ones not at all', () => {
  const tree = treeOf([ticket(1), ticket(2, 1), ticket(3, 1), ticket(4, 3), ticket(5, null, { blockedBy: [2] }), ticket(6), ticket(7, 6, { state: 'Closed' })]);
  const times = map(time(2, '2026-10-05'), time(4, '2026-09-01'));
  const ids = (...args: [Parameters<typeof rowsOf>[2], number[]?, number[]?]) => rowsOf(tree, times, args[0], args[1] ?? [], args[2] ?? []).map((r) => `${r.ticket.id}/${r.depth}`);
  expect(ids({ root: 1 }, [5, 2])).toEqual(['1/0', '3/1', '4/2', '2/1', '5/0']);
  expect(ids({ root: 1 }, [], [3])).toEqual(['1/0', '4/2', '2/1']);
  expect(ids('open')).toEqual(['1/0', '6/0']);
  expect(ids('waiting')).toEqual(['2/0', '5/0']);
  expect(ids('chosen', [7, 99])).toEqual(['7/0']);
  const circle = treeOf([ticket(1, 2), ticket(2, 1)]);
  expect(rowsOf(circle, times, { root: 1 }, [], [])).toHaveLength(2);
});

test('an arrow stays visible when a ticket starts or ends outside the period', () => {
  const bar = (from: number, to: number) => ({ from, to, isDated: true });
  // Rows are 36 high under a head of 44, so the middle of the first is at 62.
  expect(arrowPath(bar(0, 10), bar(50, 60), 1000, 0, 1)).toBe('M100 62h9V98H500');
  expect(arrowPath(bar(0, 80), bar(50, 60), 1000, 0, 1)).toBe('M800 62h9V80H489V98H500');
  expect(arrowPath(bar(0, 80), bar(50, 60), 1000, 1, 0)).toBe('M800 98h9V80H489V62H500');
  expect(arrowPath(bar(-20, 80), bar(-30, 60), 1000, 0, 1)).toBe('M800 62h9V80H5V98H16');
  expect(arrowPath(bar(-20, -5), bar(50, 60), 1000, 0, 1)).toBe('M0 62h9V98H500');
  expect(arrowPath(bar(-20, -5), bar(-3, 60), 1000, 0, 1)).toBeNull();
  expect(arrowPath(bar(0, 10), bar(50, 60), 0, 0, 1)).toBeNull();
});

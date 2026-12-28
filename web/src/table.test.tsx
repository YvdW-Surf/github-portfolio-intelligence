import { MantineProvider } from '@mantine/core';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, useLocation } from 'react-router';
import { expect, test } from 'vitest';
import { DataTable, applyTable, moment, nextSort, readSort, useTableState, type Column } from './table';

type Row = { id: number; name: string; issues: number | null; team: string; seen: string | null; note?: string };
const row = (id: number, name: string, issues: number | null, team = 'red', seen: string | null = null, note?: string): Row => ({ id, name, issues, team, seen, note });
const columns: Column<Row>[] = [
  { key: 'name', label: 'Name', sort: (r) => r.name, filter: { type: 'text', text: (r) => [r.name] }, cell: (r) => r.name },
  { key: 'issues', label: 'Issues', sort: (r) => r.issues, filter: { type: 'number', value: (r) => r.issues }, cell: (r) => r.issues },
  { key: 'team', label: 'Team', sort: (r) => r.team, filter: { type: 'choice', values: (r) => [r.team], options: [{ value: 'red', label: 'Red' }, { value: 'blue', label: 'Blue' }] }, cell: (r) => r.team },
  { key: 'seen', label: 'Seen', sort: (r) => moment(r.seen), filter: { type: 'date', value: (r) => r.seen }, cell: (r) => r.seen },
];
const search = (r: Row) => [r.name, r.team, r.note];
const ids = (rows: Row[], query: string) => applyTable(rows, columns, new URLSearchParams(query), search).map((r) => r.id);

test('several sorts apply in order, numbers in names count as numbers and empty values stay last', () => {
  const rows = [row(1, 'api-10', 5), row(2, 'api-9', 5), row(3, 'web', null), row(4, 'core', 0)];
  expect(ids(rows, 'sort=-issues,name')).toEqual([2, 1, 4, 3]);
  expect(ids(rows, 'sort=issues,-name')).toEqual([4, 1, 2, 3]);
  expect(ids(rows, '')).toEqual([1, 2, 3, 4]);
  expect(readSort(new URLSearchParams('sort=name,unknown,-name'), ['name'])).toEqual([{ key: 'name', descending: false }]);
});

test('dates sort by moment and a range includes its last day', () => {
  const rows = [row(1, 'a', 0, 'red', '2026-03-02T10:00:00.5Z'), row(2, 'b', 0, 'red', '2026-03-02T10:00:00Z'), row(3, 'c', 0, 'red', null), row(4, 'd', 0, 'red', new Date(2026, 2, 5, 23, 30).toISOString())];
  expect(ids(rows, 'sort=seen')).toEqual([2, 1, 4, 3]);
  expect(ids(rows, 'seen.from=2026-03-03&seen.to=2026-03-05')).toEqual([4]);
  expect(ids(rows, 'seen.to=2026-03-04')).toEqual([1, 2]);
});

test('search and every column filter work together, also on details without a column', () => {
  const rows = [row(1, 'api', 3, 'red', null, 'Handles SAML logins'), row(2, 'web', 3, 'blue', null, 'saml'), row(3, 'cli', 0, 'red', null, 'saml'), row(4, 'x', null, 'red', null, 'saml')];
  expect(ids(rows, 'q=saml')).toEqual([1, 2, 3, 4]);
  expect(ids(rows, 'q=logins+api')).toEqual([1]);
  expect(ids(rows, 'q=saml&team=red&issues.min=0')).toEqual([1, 3]);
  expect(ids(rows, 'team=red&team=blue&issues.min=1')).toEqual([1, 2]);
  expect(ids(rows, 'issues.min=nonsense&team=')).toEqual([1, 2, 3, 4]);
});

test('a header click goes ascending, descending, standard; adding keeps the other columns', () => {
  const up = { key: 'name', descending: false }, down = { key: 'name', descending: true }, issues = { key: 'issues', descending: true };
  expect([nextSort([], 'name', false), nextSort([up], 'name', false), nextSort([down], 'name', false)]).toEqual([[up], [down], []]);
  expect([nextSort([issues], 'name', true), nextSort([issues, up], 'name', true), nextSort([issues, down], 'name', true)]).toEqual([[issues, up], [issues, down], [issues]]);
  expect(nextSort([issues, up], 'name', false)).toEqual([up]);
});

function Shown({ rows, limit }: { rows: Row[]; limit?: number }) {
  return <><DataTable columns={columns} rows={rows} rowKey={(r) => r.id} state={useTableState()} minWidth={300} search={search} limit={limit} count={{ total: rows.length, one: 'row' }} /><output>{useLocation().search}</output></>;
}
const show = (rows: Row[], path = '/', limit?: number) => render(<MantineProvider env="test"><MemoryRouter initialEntries={[path]}><Shown rows={rows} limit={limit} /></MemoryRouter></MantineProvider>);
const names = () => screen.getAllByRole('row').slice(1).map((r) => within(r).getAllByRole('cell')[0]!.textContent);
const address = () => document.querySelector('output')!.textContent;

test('clicks and shift+clicks on the headers sort by several columns, and the labels undo it', async () => {
  show([row(1, 'b', 1), row(2, 'a', 1), row(3, 'c', 7)]);
  const user = userEvent.setup();
  await user.click(screen.getByRole('button', { name: 'Issues' }));
  await user.click(screen.getByRole('button', { name: 'Issues' }));
  await user.keyboard('{Shift>}');
  await user.click(screen.getByRole('button', { name: 'Name' }));
  await user.keyboard('{/Shift}');
  expect(names()).toEqual(['c', 'a', 'b']);
  expect(address()).toBe('?sort=-issues%2Cname');
  expect(screen.getByRole('columnheader', { name: /Issues/ }).getAttribute('aria-sort')).toBe('descending');
  await user.click(screen.getByRole('button', { name: 'Remove: Sorted by Issues ↓' }));
  expect(names()).toEqual(['a', 'b', 'c']);
  await user.click(screen.getByRole('button', { name: 'Clear all' }));
  expect(names()).toEqual(['b', 'a', 'c']);
});

test('the column menu filters, and adds a sort without a keyboard', async () => {
  show([row(1, 'b', 1, 'red'), row(2, 'a', 9, 'blue'), row(3, 'c', 7, 'red')], '/?sort=team');
  await userEvent.click(screen.getByRole('button', { name: 'Filter and sort: Issues' }));
  await userEvent.click(screen.getByRole('button', { name: 'Down' }));
  expect(names()).toEqual(['a', 'c', 'b']);
  await userEvent.type(screen.getByLabelText('At least'), '7');
  expect(names()).toEqual(['a', 'c']);
  await userEvent.keyboard('{Escape}');
  await userEvent.click(screen.getByRole('button', { name: 'Filter and sort: Team' }));
  await userEvent.click(screen.getByLabelText('Red'));
  expect(names()).toEqual(['c']);
  expect(screen.getByText('1 of 3 rows')).toBeTruthy();
});

test('filters and sorting use every row, not only the rows on screen', async () => {
  const rows = Array.from({ length: 40 }, (_, i) => row(i, `item ${i}`, i, 'red', null, i === 39 ? 'needle' : undefined));
  const { unmount } = show(rows, '/', 10);
  expect(names()).toHaveLength(10);
  await userEvent.click(screen.getByRole('button', { name: 'Show more' }));
  expect(names()).toHaveLength(40);
  unmount();
  show(rows, '/?q=needle', 10);
  expect(names()).toEqual(['item 39']);
  document.body.innerHTML = '';
  show(rows, '/?sort=-issues', 10);
  expect(names()[0]).toBe('item 39');
});

test('thousands of rows are searched, filtered and sorted quickly', () => {
  const rows = Array.from({ length: 10_000 }, (_, i) => row(i, `Item ${(i * 7919) % 10_000}`, i % 50, i % 2 ? 'red' : 'blue', '2026-03-02T10:00:00Z', `label-${i % 9} board ${i % 40}`));
  const start = performance.now();
  expect(ids(rows, 'q=board+label&team=red&issues.min=5&sort=-issues,name').length).toBeGreaterThan(4000);
  const took = performance.now() - start;
  console.log(`10,000 rows: ${Math.round(took)} ms`);
  expect(took).toBeLessThan(1000);
});

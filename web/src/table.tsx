import { ActionIcon, Button, Checkbox, Divider, Group, Popover, Stack, Table, Text, TextInput, UnstyledButton } from '@mantine/core';
import { IconArrowDown, IconArrowUp, IconArrowsSort, IconFilter, IconFilterFilled, IconX } from '@tabler/icons-react';
import { useState, type ReactNode } from 'react';
import { useSearchParams } from 'react-router';
import { ExportButton, type Column as CsvColumn } from './csv';
import { number, plural } from './ui';

export type Option = { value: string; label: string };
type SortValue = string | number | null | undefined;

/** What a column filters on. The filter looks at the data of every row, not at the text in the cell. */
type Filter<T> =
  | { type: 'text'; text: (row: T) => (string | null | undefined)[] }
  | { type: 'choice'; values: (row: T) => string[]; options: Option[] }
  | { type: 'number'; value: (row: T) => number | null | undefined }
  | { type: 'date'; value: (row: T) => string | null | undefined };

/** A column without a sort value, such as one with buttons, has a plain header. The key is its name in the address. */
export type Column<T> = { key: string; label: string; right?: boolean; sort?: (row: T) => SortValue; filter?: Filter<T>; cell: (row: T) => ReactNode };
export type Sort = { key: string; descending: boolean };

/** The sort value of a date: its moment, because text such as 10:00:00Z and 10:00:00.5Z does not sort by time. */
export const moment = (value: string | null | undefined) => (value ? Date.parse(value) : null);

/** Everything a person chose about a table is in the address, so that a view can be shared and saved. */
export function useTableState() {
  const [params, setParams] = useSearchParams();
  const change = (edit: (next: URLSearchParams) => void) => setParams((old) => { const next = new URLSearchParams(old); edit(next); return next; }, { replace: true });
  return { params, change };
}
export type TableState = ReturnType<typeof useTableState>;

/** For a second table on a page: its choices are in the address too, each name with a prefix, so that the two do not mix. */
export function scoped(state: TableState, prefix: string): TableState {
  const inner = (params: URLSearchParams) => new URLSearchParams([...params].filter(([k]) => k.startsWith(prefix)).map(([k, v]) => [k.slice(prefix.length), v]));
  return {
    params: inner(state.params),
    change: (edit) => state.change((p) => {
      const next = inner(p);
      edit(next);
      for (const key of new Set(p.keys())) if (key.startsWith(prefix)) p.delete(key);
      for (const [key, value] of next) p.append(prefix + key, value);
    }),
  };
}

/** sort=-issues,repository: open issues from high to low, then by name. Unknown and repeated columns are ignored. */
export function readSort(params: URLSearchParams, keys: string[]): Sort[] {
  const seen = new Set<string>();
  return (params.get('sort') ?? '').split(',').map((part) => ({ key: part.replace(/^-/, ''), descending: part.startsWith('-') }))
    .filter((s) => keys.includes(s.key) && !seen.has(s.key) && seen.add(s.key));
}

function writeSort(next: URLSearchParams, sorts: Sort[]) {
  if (sorts.length === 0) next.delete('sort');
  else next.set('sort', sorts.map((s) => (s.descending ? '-' : '') + s.key).join(','));
}

/** Ascending, descending, standard order. Adding keeps the other columns; otherwise this becomes the only one. */
export function nextSort(sorts: Sort[], key: string, add: boolean): Sort[] {
  const current = sorts.find((s) => s.key === key);
  if (!add) return sorts.length === 1 && current ? (current.descending ? [] : [{ key, descending: true }]) : [{ key, descending: false }];
  if (!current) return [...sorts, { key, descending: false }];
  return current.descending ? sorts.filter((s) => s !== current) : sorts.map((s) => (s === current ? { key, descending: true } : s));
}

const collator = new Intl.Collator(undefined, { numeric: true, sensitivity: 'base' });
const isEmpty = (value: SortValue) => value === null || value === undefined || value === '' || Number.isNaN(value);

/** Empty values come last in both directions. Equal rows keep the order they came in. */
export function sortRows<T>(rows: readonly T[], columns: Column<T>[], sorts: Sort[]): T[] {
  const by = sorts.map((s) => ({ value: columns.find((c) => c.key === s.key)!.sort!, sign: s.descending ? -1 : 1 }));
  return [...rows].sort((a, b) => {
    for (const { value, sign } of by) {
      const x = value(a), y = value(b);
      if (isEmpty(x) || isEmpty(y)) { if (isEmpty(x) && isEmpty(y)) continue; return isEmpty(x) ? 1 : -1; }
      const order = typeof x === 'number' && typeof y === 'number' ? x - y : collator.compare(String(x), String(y));
      if (order !== 0) return order * sign;
    }
    return 0;
  });
}

const amount = (text: string | null) => (text === null || text.trim() === '' || !Number.isFinite(Number(text)) ? null : Number(text));
/** The start of a day in local time, as the pages show dates. The last day of a range counts in full. */
export const dayStart = (text: string | null, plusDays = 0) => {
  if (!text || !/^\d{4}-\d{2}-\d{2}$/.test(text)) return null;
  const day = new Date(`${text}T00:00:00`);
  day.setDate(day.getDate() + plusDays);
  return Number.isNaN(day.getTime()) ? null : day.getTime();
};
/** The part of a GitHub address that says something: searching for "git" must not find everything. */
export const path = (url: string | null | undefined) => url?.replace(/^https:\/\/github\.com\//i, '');
const words = (text: string | null) => (text ?? '').toLowerCase().replaceAll('https://github.com/', '').split(/\s+/).filter(Boolean);
/** Every word must be somewhere, in any order and in any of the fields. */
const hasWords = (wanted: string[], fields: (string | number | null | undefined)[]) => {
  const text = fields.filter((f) => f !== null && f !== undefined).join('\n').toLowerCase();
  return wanted.every((w) => text.includes(w));
};

const names = (key: string) => [key, `${key}.min`, `${key}.max`, `${key}.from`, `${key}.to`];

/** The test and the description of the filter on one column, or null when it has none. */
function readFilter<T>(params: URLSearchParams, { key, filter }: Column<T>): { text: string; test: (row: T) => boolean } | null {
  if (!filter) return null;
  if (filter.type === 'text') {
    const wanted = words(params.get(key));
    return wanted.length === 0 ? null : { text: `contains "${params.get(key)!.trim()}"`, test: (row) => hasWords(wanted, filter.text(row)) };
  }
  if (filter.type === 'choice') {
    const chosen = params.getAll(key).filter(Boolean);
    return chosen.length === 0 ? null
      : { text: chosen.map((v) => filter.options.find((o) => o.value === v)?.label ?? v).join(' or '), test: (row) => filter.values(row).some((v) => chosen.includes(v)) };
  }
  const isDate = filter.type === 'date';
  const [low, high] = isDate ? [params.get(`${key}.from`), params.get(`${key}.to`)] : [params.get(`${key}.min`), params.get(`${key}.max`)];
  const from = isDate ? dayStart(low) : amount(low), to = isDate ? dayStart(high, 1) : amount(high);
  if (from === null && to === null) return null;
  const value = isDate ? (row: T) => moment(filter.value(row)) : filter.value;
  return {
    text: [from !== null && `${isDate ? 'from' : 'at least'} ${low}`, to !== null && `${isDate ? 'to' : 'at most'} ${high}`].filter(Boolean).join(', '),
    test: (row) => { const v = value(row); return v !== null && v !== undefined && (from === null || v >= from) && (to === null || (isDate ? v < to : v <= to)); },
  };
}

/** Search, all column filters together, then the sort: always over every row, before the page shows a part of them. */
export function applyTable<T>(rows: readonly T[], columns: Column<T>[], params: URLSearchParams, search?: (row: T) => (string | number | null | undefined)[]): T[] {
  const wanted = search ? words(params.get('q')) : [];
  const tests = columns.map((c) => readFilter(params, c)).filter((f) => f !== null);
  const found = rows.filter((row) => tests.every((f) => f.test(row)) && (wanted.length === 0 || hasWords(wanted, search!(row))));
  return sortRows(found, columns, readSort(params, columns.filter((c) => c.sort).map((c) => c.key)));
}

function Header<T>({ column, sorts, state }: { column: Column<T>; sorts: Sort[]; state: TableState }) {
  const [open, setOpen] = useState(false);
  const { key, label, filter } = column;
  if (!column.sort && !filter) return <Table.Th ta={column.right ? 'right' : undefined}>{label}</Table.Th>;
  const index = sorts.findIndex((s) => s.key === key);
  const sort = sorts[index];
  const filtered = readFilter(state.params, column) !== null;
  const setSort = (next: Sort[]) => state.change((p) => writeSort(p, next));
  const others = sorts.filter((s) => s.key !== key);
  const MenuIcon = !filter ? IconArrowsSort : filtered ? IconFilterFilled : IconFilter;
  const menu = filter ? (column.sort ? 'Filter and sort' : 'Filter') : 'Sort';
  return (
    // Assistive technology knows one sorted column; the labels above the table give the full order.
    <Table.Th ta={column.right ? 'right' : undefined} aria-sort={index === 0 ? (sort!.descending ? 'descending' : 'ascending') : undefined}>
      <Group gap={4} wrap="nowrap" justify={column.right ? 'flex-end' : undefined}>
        {column.sort
          ? <UnstyledButton fz="sm" fw={700} className="sort" title="Click to sort. Shift+click to add to the sort." onClick={(e) => setSort(nextSort(sorts, key, e.shiftKey))}>
              {label}
              {sort && <>{sort.descending ? <IconArrowDown size={14} aria-hidden /> : <IconArrowUp size={14} aria-hidden />}{sorts.length > 1 && <Text span size="xs" aria-hidden>{index + 1}</Text>}</>}
            </UnstyledButton>
          : label}
        <Popover opened={open} onChange={setOpen} position="bottom-end" withArrow trapFocus returnFocus>
          <Popover.Target>
            <ActionIcon size="sm" variant="subtle" color={filtered ? 'blue' : 'gray'} aria-label={`${menu}: ${label}${filtered ? ' (filtered)' : ''}`} onClick={() => setOpen((o) => !o)}><MenuIcon size={14} aria-hidden /></ActionIcon>
          </Popover.Target>
          <Popover.Dropdown fw={400} ta="left">
            <Stack gap="xs" miw={220}>
              {column.sort && <>
                <Group gap={4}>
                  <Button size="compact-sm" variant="default" onClick={() => setSort([{ key, descending: false }])}>Ascending</Button>
                  <Button size="compact-sm" variant="default" onClick={() => setSort([{ key, descending: true }])}>Descending</Button>
                </Group>
                {others.length > 0 && <Group gap={4}>
                  <Text size="sm">Then sort by this:</Text>
                  <Button size="compact-sm" variant="default" onClick={() => setSort([...others, { key, descending: false }])}>Up</Button>
                  <Button size="compact-sm" variant="default" onClick={() => setSort([...others, { key, descending: true }])}>Down</Button>
                </Group>}
              </>}
              {column.sort && filter && <Divider />}
              {filter && <FilterFields column={column} filter={filter} state={state} />}
              {filtered && <Button size="compact-sm" variant="subtle" onClick={() => state.change((p) => names(key).forEach((n) => p.delete(n)))}>Clear this filter</Button>}
            </Stack>
          </Popover.Dropdown>
        </Popover>
      </Group>
    </Table.Th>
  );
}

function FilterFields<T>({ column: { key, label }, filter, state }: { column: Column<T>; filter: Filter<T>; state: TableState }) {
  const field = (name: string, title: string, type: string) => (
    <TextInput label={title} type={type} value={state.params.get(name) ?? ''} onChange={(e) => { const { value } = e.currentTarget; state.change((p) => (value ? p.set(name, value) : p.delete(name))); }} />
  );
  if (filter.type === 'text') return field(key, `${label} contains`, 'search');
  if (filter.type === 'number') return <Group grow>{field(`${key}.min`, 'At least', 'number')}{field(`${key}.max`, 'At most', 'number')}</Group>;
  if (filter.type === 'date') return <>{field(`${key}.from`, 'From', 'date')}{field(`${key}.to`, 'To', 'date')}</>;
  const chosen = state.params.getAll(key);
  const toggle = (value: string) => state.change((p) => { p.delete(key); for (const v of chosen.includes(value) ? chosen.filter((c) => c !== value) : [...chosen, value]) p.append(key, v); });
  return <Stack gap={6} mah={280} style={{ overflowY: 'auto' }}>{filter.options.map((o) => <Checkbox key={o.value} size="sm" label={o.label} checked={chosen.includes(o.value)} onChange={() => toggle(o.value)} />)}</Stack>;
}

/** What is active, in words, each with a button to remove it. */
function Active<T>({ columns, sorts, state, clears }: { columns: Column<T>[]; sorts: Sort[]; state: TableState; clears: string[] }) {
  const label = (key: string) => columns.find((c) => c.key === key)!.label;
  const chips = [
    ...columns.flatMap((c) => { const f = readFilter(state.params, c); return f ? [{ id: `f-${c.key}`, text: `${c.label}: ${f.text}`, remove: (p: URLSearchParams) => names(c.key).forEach((n) => p.delete(n)) }] : []; }),
    ...sorts.map((s, i) => ({ id: `s-${s.key}`, text: `${i === 0 ? 'Sorted by' : 'then by'} ${label(s.key)} ${s.descending ? '↓' : '↑'}`, remove: (p: URLSearchParams) => writeSort(p, sorts.filter((x) => x !== s)) })),
  ];
  if (chips.length === 0) return null;
  return (
    <Group gap={6}>
      {chips.map((c) => <Button key={c.id} size="compact-xs" variant="light" rightSection={<IconX size={12} aria-hidden />} aria-label={`Remove: ${c.text}`} onClick={() => state.change(c.remove)}>{c.text}</Button>)}
      <Button size="compact-xs" variant="subtle" onClick={() => state.change((p) => { for (const n of [...columns.flatMap((c) => names(c.key)), 'sort', ...clears]) p.delete(n); })}>Clear all</Button>
    </Group>
  );
}

type DataTableProps<T> = {
  columns: Column<T>[]; rows: readonly T[]; rowKey: (row: T) => string | number; state: TableState; minWidth: number;
  /** All that is known about a row, also what no column shows. The search box looks through this. */
  search?: (row: T) => (string | number | null | undefined)[];
  /** With a name for the rows, the table says how many of the total match. */
  count?: { total: number; one: string; many?: string };
  exported?: { name: string; columns: readonly CsvColumn<T>[] };
  /** Other names in the address that "Clear all" also clears. */
  clears?: string[];
  /** Rows shown at first. Filters, sorting and the export always use all of them. */
  limit?: number;
};

/** A table with a sort and a filter on every column. */
export function DataTable<T>({ columns, rows, rowKey, state, minWidth, search, count, exported, clears = [], limit = 300 }: DataTableProps<T>) {
  const [shown, setShown] = useState(limit);
  const list = applyTable(rows, columns, state.params, search);
  const sorts = readSort(state.params, columns.filter((c) => c.sort).map((c) => c.key));
  return (
    <>
      {(count || exported) && <Group justify="space-between">
        {count && <Text size="sm" role="status">{number(list.length)} of {plural(count.total, count.one, count.many)}</Text>}
        {exported && <ExportButton name={exported.name} rows={list} columns={exported.columns} />}
      </Group>}
      <Active columns={columns} sorts={sorts} state={state} clears={clears} />
      <Table.ScrollContainer minWidth={minWidth}>
        <Table verticalSpacing="sm">
          <Table.Thead><Table.Tr>{columns.map((c) => <Header key={c.key} column={c} sorts={sorts} state={state} />)}</Table.Tr></Table.Thead>
          <Table.Tbody>
            {list.slice(0, shown).map((row) => <Table.Tr key={rowKey(row)}>{columns.map((c) => <Table.Td key={c.key} ta={c.right ? 'right' : undefined}>{c.cell(row)}</Table.Td>)}</Table.Tr>)}
            {list.length === 0 && <Table.Tr><Table.Td colSpan={columns.length}><Text size="sm" c="dimmed">Nothing matches these filters.</Text></Table.Td></Table.Tr>}
          </Table.Tbody>
        </Table>
      </Table.ScrollContainer>
      {list.length > shown && <Group gap="sm"><Text size="sm" c="dimmed">Showing the first {number(shown)} of {number(list.length)}. Filters and sorting use all of them.</Text><Button size="xs" variant="default" onClick={() => setShown((n) => n + Math.max(limit, 100))}>Show more</Button></Group>}
    </>
  );
}

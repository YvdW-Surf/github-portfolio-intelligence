import { Anchor, Card, Group, Table, Text, Title } from '@mantine/core';
import { useState, type ReactNode } from 'react';
import { Link } from 'react-router';
import { number, plural } from './ui';

const width = 640, height = 220, left = 40, bottom = 34, top = 10;
const inner = width - left, plot = height - top - bottom;

export type Line = { value: number; label: string };
export type Series<T> = { label: string; color: string; value: (row: T) => number };

/** Round steps, at most six, up to at least the highest value. */
export function ticks(max: number): number[] {
  const rough = Math.max(max, 1) / 5, power = 10 ** Math.floor(Math.log10(rough));
  const step = Math.max(1, [1, 2, 5, 10].map((n) => n * power).find((n) => n >= rough)!);
  return Array.from({ length: Math.ceil(Math.max(max, 1) / step) + 1 }, (_, i) => i * step);
}

/** A few very old items would press all others flat. They are drawn at the top edge instead, as triangles. */
export function capOf(values: number[], lines: number[]): number {
  const sorted = [...values].sort((a, b) => a - b);
  const most = sorted[Math.floor(sorted.length * 0.9)] ?? 1;
  return Math.max(1, Math.min(sorted.at(-1) ?? 1, Math.max(most, ...lines) * 1.2), ...lines.map((l) => l * 1.1));
}

/** The frame of every chart: a title, what the pointer is on, the drawing, and the same data as a table. */
function Chart({ title, hint, shown, legend, label, onLeave, children, table }: { title: string; hint: string; shown: string | null; legend?: { label: string; color: string }[]; label: string; onLeave: () => void; children: ReactNode; table?: ReactNode }) {
  const id = `chart-${title.replace(/\W/g, '')}`;
  return (
    <Card withBorder component="section" aria-labelledby={id}>
      <Title order={2} size="h4" id={id}>{title}</Title>
      <Text size="sm" c="dimmed" mb="xs" mih={40} aria-live="polite">{shown ?? hint}</Text>
      {legend && <Group gap="md" mb={4}>{legend.map((l) => <Group key={l.label} gap={6}><span className="swatch" style={{ background: l.color }} /><Text size="xs">{l.label}</Text></Group>)}</Group>}
      <svg viewBox={`0 0 ${width} ${height}`} width="100%" role="img" aria-label={label} onMouseLeave={onLeave}>{children}</svg>
      {table && <details><summary><Text span size="sm">Show as table</Text></summary><Table.ScrollContainer minWidth={320} mah={320}>{table}</Table.ScrollContainer></details>}
    </Card>
  );
}

function Axis({ values, y }: { values: number[]; y: (v: number) => number }) {
  return <>{values.map((v) => (
    <g key={v}>
      <line x1={left} x2={width} y1={y(v)} y2={y(v)} stroke="var(--mantine-color-default-border)" strokeWidth={v === 0 ? 1.5 : 0.75} />
      <text x={left - 6} y={y(v) + 4} textAnchor="end" fontSize="11" fill="var(--mantine-color-dimmed)">{number(v)}</text>
    </g>
  ))}</>;
}

const Name = ({ x, children, anchor = 'middle' }: { x: number; children: string; anchor?: 'start' | 'middle' | 'end' }) => <text x={x} y={height - bottom + 16} textAnchor={anchor} fontSize="11" fill="var(--mantine-color-dimmed)">{children}</text>;

export type Dot = { id: number; x: number; days: number; title: string; text: string };

const DotTable = ({ dots }: { dots: Dot[] }) => (
  <Table>
    <Table.Thead><Table.Tr><Table.Th>Item</Table.Th><Table.Th ta="right">Days</Table.Th></Table.Tr></Table.Thead>
    <Table.Tbody>{[...dots].sort((a, b) => b.days - a.days).map((d) => <Table.Tr key={d.id}><Table.Td><Anchor component={Link} to={`/items/${d.id}`}>{d.title}</Anchor></Table.Td><Table.Td ta="right">{number(Math.round(d.days * 10) / 10)}</Table.Td></Table.Tr>)}</Table.Tbody>
  </Table>
);

/** One dot per item, with days on the vertical axis and target lines. A click opens the item. */
export function DotChart({ title, hint, dots, lines, color, labels, separators = [] }: { title: string; hint: string; dots: Dot[]; lines: Line[]; color: string; labels: { x: number; text: string; anchor?: 'start' | 'middle' | 'end' }[]; separators?: number[] }) {
  const [shown, setShown] = useState<Dot | null>(null);
  const cap = capOf(dots.map((d) => d.days), lines.map((l) => l.value));
  const steps = ticks(cap), max = Math.max(cap, steps.at(-1)!);
  const y = (v: number) => top + plot - (Math.min(v, max) / max) * plot;
  const x = (share: number) => left + 8 + share * (inner - 16);
  const above = dots.filter((d) => d.days > max).length;
  return (
    <Chart title={title} label={`${title}: ${plural(dots.length, 'item')}. ${lines.map((l) => l.label).join('. ')}`} hint={above ? `${hint} ${plural(above, 'item is', 'items are')} above the chart, marked with a triangle.` : hint} shown={shown?.text ?? null} onLeave={() => setShown(null)} table={<DotTable dots={dots} />}>
      <Axis values={steps} y={y} />
      {separators.map((s) => <line key={s} x1={x(s)} x2={x(s)} y1={top} y2={top + plot} stroke="var(--mantine-color-default-border)" strokeWidth={0.75} />)}
      {labels.map((l) => <Name key={l.text + l.x} x={x(l.x)} anchor={l.anchor}>{l.text}</Name>)}
      {dots.map((d) => (
        <Link key={d.id} to={`/items/${d.id}`} tabIndex={-1} onMouseEnter={() => setShown(d)}>
          {d.days > max ? <path d={`M ${x(d.x) - 5} ${top + 9} h 10 l -5 -9 z`} fill={color} /> : <circle cx={x(d.x)} cy={y(d.days)} r={shown?.id === d.id ? 6 : 4} fill={color} fillOpacity={0.75} stroke="var(--mantine-color-body)" strokeWidth={1} />}
          <circle cx={x(d.x)} cy={y(d.days)} r={9} fill="transparent" />
        </Link>
      ))}
      {lines.map((l, i) => (
        <g key={l.label} pointerEvents="none">
          <line x1={left} x2={width} y1={y(l.value)} y2={y(l.value)} stroke="var(--mantine-color-text)" strokeWidth={1.5} strokeDasharray={i === 0 ? '6 4' : '2 4'} />
          <text x={width - 2} y={y(l.value) + (i > 0 && Math.abs(y(l.value) - y(lines[0]!.value)) < 14 ? 12 : -4)} textAnchor="end" fontSize="11" fontWeight={600} fill="var(--mantine-color-text)" stroke="var(--mantine-color-body)" strokeWidth={3} paintOrder="stroke">{l.label}</text>
        </g>
      ))}
    </Chart>
  );
}

type RowsProps<T> = { title: string; hint: string; rows: T[]; name: (row: T) => string; short: (row: T) => string; first: string; series: Series<T>[] };
const describe = <T,>(row: T, name: string, series: Series<T>[]) => `${name}: ${series.map((s) => `${s.label.toLowerCase()} ${number(s.value(row))}`).join(', ')}.`;
const RowsTable = <T,>({ rows, name, first, series }: Pick<RowsProps<T>, 'rows' | 'name' | 'first' | 'series'>) => (
  <Table>
    <Table.Thead><Table.Tr><Table.Th>{first}</Table.Th>{series.map((s) => <Table.Th key={s.label} ta="right">{s.label}</Table.Th>)}</Table.Tr></Table.Thead>
    <Table.Tbody>{rows.map((r) => <Table.Tr key={name(r)}><Table.Td>{name(r)}</Table.Td>{series.map((s) => <Table.Td key={s.label} ta="right">{number(s.value(r))}</Table.Td>)}</Table.Tr>)}</Table.Tbody>
  </Table>
);

/** Bars side by side per row, such as a sprint. */
export function GroupedBars<T>({ title, hint, rows, name, short, first, series }: RowsProps<T>) {
  const [shown, setShown] = useState<number | null>(null);
  const steps = ticks(Math.max(...rows.flatMap((r) => series.map((s) => s.value(r)))));
  const y = (v: number) => top + plot - (v / steps.at(-1)!) * plot;
  const slot = inner / Math.max(1, rows.length), bar = Math.min(18, (slot - 8) / series.length - 2);
  const every = Math.ceil(rows.length / 7);
  return (
    <Chart title={title} label={title} hint={hint} shown={shown === null ? null : describe(rows[shown]!, name(rows[shown]!), series)} legend={series} onLeave={() => setShown(null)} table={<RowsTable rows={rows} name={name} first={first} series={series} />}>
      <Axis values={steps} y={y} />
      {rows.map((r, i) => {
        const middle = left + slot * (i + 0.5), start = middle - (series.length * (bar + 2) - 2) / 2;
        return (
          <g key={name(r)} onMouseEnter={() => setShown(i)}>
            <rect x={left + slot * i} y={top} width={slot} height={plot} fill={shown === i ? 'var(--mantine-color-default-hover)' : 'transparent'} />
            {series.map((s, n) => s.value(r) > 0 && <rect key={s.label} x={start + n * (bar + 2)} y={y(s.value(r))} width={bar} height={top + plot - y(s.value(r))} rx={bar > 6 ? 2 : 0} fill={s.color} />)}
            {(rows.length - 1 - i) % every === 0 && <Name x={middle}>{short(r)}</Name>}
          </g>
        );
      })}
    </Chart>
  );
}

/** Areas on top of each other over time; the first series lies at the bottom. */
export function StackedArea<T>({ title, hint, rows, name, short, first, series }: RowsProps<T>) {
  const [shown, setShown] = useState<number | null>(null);
  const until = (r: T, n: number) => series.slice(0, n).reduce((sum, s) => sum + s.value(r), 0);
  const steps = ticks(Math.max(...rows.map((r) => until(r, series.length))));
  const y = (v: number) => top + plot - (v / steps.at(-1)!) * plot;
  const x = (i: number) => left + (inner * i) / Math.max(1, rows.length - 1);
  const every = Math.ceil(rows.length / 7);
  return (
    <Chart title={title} label={title} hint={hint} shown={shown === null ? null : describe(rows[shown]!, name(rows[shown]!), series)} legend={[...series].reverse()} onLeave={() => setShown(null)} table={<RowsTable rows={rows} name={name} first={first} series={series} />}>
      <Axis values={steps} y={y} />
      {series.map((s, n) => (
        <path key={s.label} fill={s.color} stroke="var(--mantine-color-body)" strokeWidth={1.5}
          d={`M ${rows.map((r, i) => `${x(i)} ${y(until(r, n + 1))}`).join(' L ')} L ${rows.map((r, i) => `${x(i)} ${y(until(r, n))}`).reverse().join(' L ')} Z`} />
      ))}
      {shown !== null && <line x1={x(shown)} x2={x(shown)} y1={top} y2={top + plot} stroke="var(--mantine-color-text)" />}
      {rows.map((r, i) => (
        <g key={name(r)} onMouseEnter={() => setShown(i)}>
          <rect x={x(i) - inner / rows.length / 2} y={top} width={inner / rows.length} height={plot} fill="transparent" />
          {(rows.length - 1 - i) % every === 0 && <Name x={x(i)} anchor={i === rows.length - 1 ? 'end' : i === 0 ? 'start' : 'middle'}>{short(r)}</Name>}
        </g>
      ))}
    </Chart>
  );
}

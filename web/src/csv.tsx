import { Button } from '@mantine/core';
import { IconDownload } from '@tabler/icons-react';

export type Cell = string | number | boolean | null | undefined;
export type Column<T> = [header: string, value: (row: T) => Cell];

/**
 * One CSV cell. Text that starts with =, +, -, @, a tab or a carriage return would run as a formula in a spreadsheet,
 * so it gets a leading apostrophe. Numbers stay numbers, so a negative number is not changed.
 */
export function csvCell(value: Cell): string {
  if (value === null || value === undefined) return '';
  if (typeof value === 'number') return Number.isFinite(value) ? String(value) : '';
  if (typeof value === 'boolean') return value ? 'yes' : 'no';
  const text = /^[=+\-@\t\r]/.test(value) ? `'${value}` : value;
  return /[",\r\n]/.test(text) || text !== text.trim() ? `"${text.replaceAll('"', '""')}"` : text;
}

/** RFC 4180, with Windows line ends and a byte order mark, so that Excel reads the accents in names. */
export function toCsv<T>(rows: readonly T[], columns: readonly Column<T>[]): string {
  const lines = [columns.map(([header]) => csvCell(header)), ...rows.map((row) => columns.map(([, value]) => csvCell(value(row))))];
  return '\uFEFF' + lines.map((cells) => cells.join(',')).join('\r\n') + '\r\n';
}

/** A date as yyyy-mm-dd, which every spreadsheet reads in any language. */
export const isoDate = (value: string | null | undefined) => (value ? value.slice(0, 10) : null);

/**
 * Downloads the rows the page shows, with its filters. They come from the server already limited to what this user may see,
 * so an export never holds more than the page.
 */
export function ExportButton<T>({ name, rows, columns }: { name: string; rows: readonly T[]; columns: readonly Column<T>[] }) {
  const download = () => {
    const url = URL.createObjectURL(new Blob([toCsv(rows, columns)], { type: 'text/csv;charset=utf-8' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = `${name}-${new Date().toISOString().slice(0, 10)}.csv`;
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 0);
  };
  return <Button variant="default" size="xs" leftSection={<IconDownload size={14} aria-hidden />} onClick={download} disabled={rows.length === 0}>Export CSV</Button>;
}

import type { Relationship } from './api';

/** A board or a repository on the map: "b" or "r" with its number. */
export type NodeKey = `${'b' | 'r'}${number}`;
export type Edge = { relationship: Relationship; board: NodeKey; repository: NodeKey };
export type Selection = { board?: NodeKey; repository?: NodeKey };
export type Layout = { boards: NodeKey[]; repositories: NodeKey[]; y: Map<NodeKey, number>; height: number };

export const rowHeight = 30;
/** Counting crossings compares every pair of lines, so a very large map takes the last order instead of the best one. */
const maxCounted = 500;

export const edgeOf = (r: Relationship): Edge => ({ relationship: r, board: `b${r.projectId}`, repository: `r${r.repositoryId}` });
export const isOwn = (e: Edge, s: Selection) => (s.board !== undefined || s.repository !== undefined) && (!s.board || e.board === s.board) && (!s.repository || e.repository === s.repository);

/** What is connected to the selection, and what else those are connected to: one step further, so that a click there continues the walk. */
export function around(edges: Edge[], s: Selection): Edge[] {
  if (!s.board && !s.repository) return edges;
  if (s.board && s.repository) return edges.filter((e) => e.board === s.board || e.repository === s.repository);
  const near = new Set(edges.filter((e) => isOwn(e, s)).map((e) => (s.board ? e.repository : e.board)));
  return edges.filter((e) => near.has(s.board ? e.repository : e.board));
}

function crossings(edges: Edge[], boards: NodeKey[], repositories: NodeKey[]) {
  const left = new Map(boards.map((k, i) => [k, i])), right = new Map(repositories.map((k, i) => [k, i]));
  const at = edges.map((e) => [left.get(e.board)!, right.get(e.repository)!] as const);
  let count = 0;
  for (let i = 0; i < at.length; i++) for (let j = i + 1; j < at.length; j++) if ((at[i]![0] - at[j]![0]) * (at[i]![1] - at[j]![1]) < 0) count++;
  return count;
}

const mean = (values: number[]) => values.reduce((sum, v) => sum + v, 0) / values.length;

/**
 * Two columns with as few crossing lines as a simple method finds: again and again, each side is sorted by the average place of what it is
 * connected to. Groups that share nothing stay apart, the largest first. The shorter column then lines up with the longer one.
 */
export function arrange(edges: Edge[]): Layout {
  const neighbours = new Map<NodeKey, NodeKey[]>();
  const add = (from: NodeKey, to: NodeKey) => { const list = neighbours.get(from); if (list) list.push(to); else neighbours.set(from, [to]); };
  for (const e of edges) { add(e.board, e.repository); add(e.repository, e.board); }

  const seen = new Set<NodeKey>(), groups: NodeKey[][] = [];
  for (const key of neighbours.keys()) {
    if (seen.has(key)) continue;
    seen.add(key);
    const group = [key];
    for (const k of group) for (const n of neighbours.get(k)!) if (!seen.has(n)) { seen.add(n); group.push(n); }
    groups.push(group);
  }
  groups.sort((a, b) => b.length - a.length);

  const boards: NodeKey[] = [], repositories: NodeKey[] = [];
  for (const group of groups) {
    let b = group.filter((k) => k.startsWith('b')), r = group.filter((k) => k.startsWith('r'));
    const members = new Set(b), own = edges.filter((e) => members.has(e.board)), counted = own.length <= maxCounted;
    const sorted = (side: NodeKey[], other: NodeKey[]) => {
      const place = new Map(other.map((k, i) => [k, i]));
      const weight = new Map(side.map((k) => [k, mean(neighbours.get(k)!.map((n) => place.get(n)!))]));
      return [...side].sort((x, y) => weight.get(x)! - weight.get(y)!);
    };
    let best = { count: counted ? crossings(own, b, r) : Infinity, b, r };
    for (let n = 0; n < 16; n++) {
      b = sorted(b, r);
      r = sorted(r, b);
      const count = counted ? crossings(own, b, r) : 0;
      if (count < best.count || !counted) best = { count, b, r };
    }
    boards.push(...best.b);
    repositories.push(...best.r);
  }

  const [long, short] = repositories.length >= boards.length ? [repositories, boards] : [boards, repositories];
  const y = new Map(long.map((k, i) => [k, i * rowHeight]));
  const places: number[] = [];
  for (const k of short) places.push(Math.max(mean(neighbours.get(k)!.map((n) => y.get(n)!)), places.length > 0 ? places.at(-1)! + rowHeight : 0));
  // Pushed below the end: move up again, as far as needed.
  let limit = (long.length - 1) * rowHeight;
  for (let i = places.length - 1; i >= 0; i--) { places[i] = Math.min(places[i]!, limit); limit = places[i]! - rowHeight; }
  short.forEach((k, i) => y.set(k, places[i]!));
  return { boards, repositories, y, height: long.length * rowHeight };
}

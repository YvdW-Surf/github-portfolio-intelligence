import type { Ticket, TicketStage } from './api';

/** Tickets with their links in both directions. */
export type TicketTree = { byId: Map<number, Ticket>; children: Map<number, Ticket[]>; blocks: Map<number, Ticket[]> };

/** From the start of the work to the end. The last ones say nothing about progress. */
export const stages: TicketStage[] = ['Done', 'Delivered', 'Review', 'Development', 'Waiting', 'Blocked', 'ToDo', 'Unknown', 'NoBoard', 'Excluded'];

export function treeOf(tickets: Ticket[]): TicketTree {
  const tree: TicketTree = { byId: new Map(tickets.map((t) => [t.id, t])), children: new Map(), blocks: new Map() };
  const add = (map: Map<number, Ticket[]>, id: number, t: Ticket) => { const list = map.get(id); if (list) list.push(t); else map.set(id, [t]); };
  for (const t of tickets) {
    if (t.parentId !== null) add(tree.children, t.parentId, t);
    for (const id of t.blockedBy) add(tree.blocks, id, t);
  }
  return tree;
}

export const childrenOf = (tree: TicketTree, id: number) => tree.children.get(id) ?? [];

/** The tickets at the ends of the branches: the work itself. A ticket with children is counted by them. */
export function leavesOf(tree: TicketTree, id: number): Ticket[] {
  const leaves: Ticket[] = [], seen = new Set([id]), open = [id];
  for (const next of open)
    for (const child of childrenOf(tree, next)) {
      // Links are read at different moments, so for a short time they can form a circle.
      if (seen.has(child.id)) continue;
      seen.add(child.id);
      if (tree.children.has(child.id)) open.push(child.id); else leaves.push(child);
    }
  return leaves;
}

/** Everything below a ticket, also the tickets that have tickets below them. */
export function below(tree: TicketTree, id: number): Ticket[] {
  const all: Ticket[] = [], seen = new Set([id]), open = [id];
  for (const next of open) for (const child of childrenOf(tree, next)) if (!seen.has(child.id)) { seen.add(child.id); all.push(child); open.push(child.id); }
  return all;
}

/** The highest ticket first. */
export function ancestorsOf(tree: TicketTree, ticket: Ticket): Ticket[] {
  const above: Ticket[] = [], seen = new Set([ticket.id]);
  for (let next = tree.byId.get(ticket.parentId ?? 0); next && !seen.has(next.id); next = tree.byId.get(next.parentId ?? 0)) { seen.add(next.id); above.unshift(next); }
  return above;
}

/** The open tickets it waits for. A ticket that is finished itself waits for nothing. */
export const waitsFor = (tree: TicketTree, t: Ticket) =>
  (t.state !== 'Open' || t.stage === 'Done' ? [] : t.blockedBy.map((id) => tree.byId.get(id)).filter((b) => b !== undefined && b.state === 'Open' && b.stage !== 'Done') as Ticket[]);

const order: TicketStage[] = ['Blocked', 'Development', 'Review', 'Waiting', 'Delivered', 'ToDo', 'Unknown', 'NoBoard', 'Done', 'Excluded'];

/** Per repository, the largest group first. Within one, what is worked on comes first and what is done last. */
export function byRepository(tickets: Ticket[]): [repository: string, tickets: Ticket[]][] {
  const groups = new Map<string, Ticket[]>();
  for (const t of tickets) { const name = t.repository ?? ''; const list = groups.get(name); if (list) list.push(t); else groups.set(name, [t]); }
  for (const list of groups.values()) list.sort((a, b) => order.indexOf(a.stage) - order.indexOf(b.stage) || (a.number ?? 0) - (b.number ?? 0));
  return [...groups].sort((a, b) => b[1].length - a[1].length || a[0].localeCompare(b[0]));
}

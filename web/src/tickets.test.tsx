import { expect, test } from 'vitest';
import type { Ticket } from './api';
import { ancestorsOf, byRepository, leavesOf, treeOf, waitsFor } from './tickets';

const ticket = (id: number, parentId: number | null = null, rest: Partial<Ticket> = {}): Ticket =>
  ({ id, title: `Ticket ${id}`, url: null, repository: 'acme/api', number: id, isPrivate: false, state: 'Open', issueType: null, projectId: 1, project: 'Roadmap', status: 'To do', stage: 'ToDo', parentId, blockedBy: [], ...rest });
const ids = (list: Ticket[]) => list.map((t) => t.id);

test('only the ends of the branches count, on every level', () => {
  const tree = treeOf([ticket(1), ticket(2, 1), ticket(3, 1), ticket(4, 2), ticket(5, 4), ticket(6, 4)]);
  expect(ids(leavesOf(tree, 1)).sort()).toEqual([3, 5, 6]);
  expect(ids(ancestorsOf(tree, tree.byId.get(5)!))).toEqual([1, 2, 4]);
});

test('links that form a circle do not hang the page', () => {
  const tree = treeOf([ticket(1, 2), ticket(2, 1), ticket(3, 2)]);
  expect(ids(leavesOf(tree, 1))).toEqual([3]);
  expect(ids(ancestorsOf(tree, tree.byId.get(1)!))).toEqual([2]);
});

test('a ticket waits only for open work, and not when it is finished itself', () => {
  const tree = treeOf([ticket(1), ticket(2, null, { state: 'Closed' }), ticket(3, null, { stage: 'Done' }), ticket(4, null, { blockedBy: [1, 2, 3, 99] }), ticket(5, null, { blockedBy: [1], stage: 'Done' })]);
  expect(ids(waitsFor(tree, tree.byId.get(4)!))).toEqual([1]);
  expect(waitsFor(tree, tree.byId.get(5)!)).toEqual([]);
});

test('the largest repository comes first, and within it the work in progress', () => {
  const groups = byRepository([ticket(1, null, { repository: 'acme/web' }), ticket(2, null, { stage: 'Done' }), ticket(3), ticket(4, null, { stage: 'Development' })]);
  expect(groups.map(([name, list]) => [name, ids(list)])).toEqual([['acme/api', [4, 3, 2]], ['acme/web', [1]]]);
});

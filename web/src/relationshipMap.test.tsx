import { expect, test } from 'vitest';
import type { Relationship } from './api';
import { around, arrange, edgeOf, rowHeight } from './relationshipMap';

const edge = (projectId: number, repositoryId: number) => edgeOf({ projectId, repositoryId, projectTitle: '', repositoryName: '', state: 'Confirmed', decision: 'None', isLinked: true, itemCount: 1, inferredReferences: 0, hasConflict: false } satisfies Relationship);

test('lines that need not cross do not, and groups that share nothing stay apart', () => {
  // Boards 1 and 2 share repository 11; board 3 has its own. The order they come in would cross.
  const { boards, repositories } = arrange([edge(3, 13), edge(1, 12), edge(2, 10), edge(1, 11), edge(2, 11)]);
  expect(boards[2]).toBe('b3');
  expect(repositories[3]).toBe('r13');
  expect(repositories[1]).toBe('r11');
  expect(repositories.indexOf('r12') < 1).toBe(boards[0] === 'b1');
});

test('the shorter column lines up with the longer one, without rows on top of each other or outside', () => {
  const edges = [...Array.from({ length: 9 }, (_, i) => edge(1, 100 + i)), edge(2, 108), edge(3, 108), edge(4, 108)];
  const { boards, repositories, y, height } = arrange(edges);
  expect([boards.length, repositories.length, height]).toEqual([4, 9, 9 * rowHeight]);
  for (const side of [boards, repositories]) side.forEach((k, i) => {
    expect(y.get(k)!).toBeGreaterThanOrEqual(i === 0 ? 0 : y.get(side[i - 1]!)! + rowHeight);
    expect(y.get(k)!).toBeLessThanOrEqual(height - rowHeight);
  });
  expect(arrange([])).toMatchObject({ boards: [], repositories: [], height: 0 });
});

test('a selection keeps what is connected to it and one step further', () => {
  const edges = [edge(1, 10), edge(2, 10), edge(2, 11), edge(3, 11), edge(4, 12)];
  const ids = (list: typeof edges) => list.map((e) => `${e.board}${e.repository}`);
  expect(ids(around(edges, { board: 'b1' }))).toEqual(['b1r10', 'b2r10']);
  expect(ids(around(edges, { repository: 'r10' }))).toEqual(['b1r10', 'b2r10', 'b2r11']);
  expect(ids(around(edges, { board: 'b2', repository: 'r11' }))).toEqual(['b2r10', 'b2r11', 'b3r11']);
  expect(around(edges, {})).toHaveLength(5);
});

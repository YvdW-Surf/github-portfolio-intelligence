// Fetches Projects V2 status-change events for issues already in discovery.json. Read-only.
// Run after discover.mjs. No actor names are requested or stored.
import { execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync } from 'node:fs';
const token = execFileSync('gh', ['auth', 'token'], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }).trim();
const d = JSON.parse(readFileSync('discovery-output/discovery.json', 'utf8'));
const ids = d.organisations.flatMap(o => o.repos).flatMap(r => r.recentIssues ?? []).filter(i => i.statusChanges.totalCount).map(i => i.id);
const EV = 'timelineItems(first:100,after:$after,itemTypes:[PROJECT_V2_ITEM_STATUS_CHANGED_EVENT]){pageInfo{hasNextPage endCursor} nodes{... on ProjectV2ItemStatusChangedEvent{id createdAt previousStatus status wasAutomated project{id}}}}';
const Q = `query($ids:[ID!]!,$after:String){rateLimit{cost} nodes(ids:$ids){... on Issue{id ${EV}}}}`;
let cost = 0; const gaps = [], out = {};
async function gql(variables) {
  for (let a = 0; ; a++) {
    try {
      const r = await fetch('https://api.github.com/graphql', { method: 'POST', signal: AbortSignal.timeout(30000), headers: { authorization: `Bearer ${token}`, 'user-agent': 'portfolio-discovery' }, body: JSON.stringify({ query: Q, variables }) });
      const b = await r.json(); if (!b.data) throw new Error(JSON.stringify(b).slice(0, 200));
      if (b.errors) gaps.push(...b.errors.map(e => e.message)); cost += b.data.rateLimit.cost; return b.data.nodes;
    } catch (e) { if (a >= 3) throw e; await new Promise(r => setTimeout(r, 1000 * 2 ** a)); }
  }
}
const batches = []; for (let i = 0; i < ids.length; i += 40) batches.push(ids.slice(i, i + 40));
await Promise.all(Array.from({ length: 8 }, async () => {
  for (let b; (b = batches.shift());) for (const n of await gql({ ids: b, after: null })) {
    if (!n) { gaps.push('null issue'); continue; }
    out[n.id] = n.timelineItems.nodes; let p = n.timelineItems.pageInfo;
    while (p.hasNextPage) { const [m] = await gql({ ids: [n.id], after: p.endCursor }); out[n.id].push(...m.timelineItems.nodes); p = m.timelineItems.pageInfo; }
  }
}));
writeFileSync('discovery-output/status-history.json', JSON.stringify({ gaps, events: out }));
console.log(JSON.stringify({ issues: ids.length, events: Object.values(out).flat().length, cost, gaps: gaps.length }));

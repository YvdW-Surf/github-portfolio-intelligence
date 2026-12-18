// Builds discovery-output/inventory.md from discovery.json. Offline: makes no API calls.
import { readFileSync, writeFileSync } from 'node:fs';
const d = JSON.parse(readFileSync('discovery-output/discovery.json', 'utf8'));
const asOf = new Date(d.startedAt);
const cutoff = new Date(asOf); cutoff.setUTCMonth(cutoff.getUTCMonth() - 7);
const day = s => s ? s.slice(0, 10) : 'none';
const esc = s => String(s ?? '').replace(/\|/g, '\\|').replace(/\s+/g, ' ');
const table = (h, rows) => rows.length ? [`| ${h.join(' | ')} |`, `|${h.map(() => '---').join('|')}|`, ...rows.map(r => `| ${r.map(esc).join(' | ')} |`)].join('\n') : '_None._';

const FAIL = new Set(['failure', 'timed_out', 'startup_failure', 'action_required']);
const runState = w => {
  if (w.state !== 'active') return 'disabled';
  if (!w.runs) return 'unknown';
  if (!w.runs.length) return 'no default-branch run';
  const done = w.runs.find(r => r.status === 'completed' && !['skipped', 'neutral'].includes(r.conclusion));
  if (w.runs[0].status !== 'completed') return 'in progress';
  if (!done) return 'unknown';
  return done.conclusion === 'success' ? 'passing' : FAIL.has(done.conclusion) ? 'failing' : done.conclusion === 'cancelled' ? 'cancelled' : 'unknown';
};
const repos = d.organisations.flatMap(o => o.repos.map(r => {
  const states = (r.workflows ?? []).map(runState);
  const has = s => states.includes(s);
  const ci = r.workflows === null ? 'unknown' : !r.workflows.length ? 'no workflow' : has('failing') ? 'failing' : has('in progress') ? 'in progress'
    : has('passing') ? 'passing' : has('cancelled') ? 'cancelled' : has('unknown') ? 'unknown' : 'no default-branch run';
  return { ...r, org: o.login, states, ci, stale: r.lastCommit ? new Date(r.lastCommit) < cutoff : null,
    humanStale: r.lastHumanCommit ? new Date(r.lastHumanCommit) < cutoff : null };
}));
const act = repos.filter(r => !r.isArchived);
const issues = repos.flatMap(r => (r.recentIssues ?? []).map(i => ({ ...i, repo: r.nameWithOwner, org: r.org })));
const n = (a, f) => a.filter(f).length;
const count = (a, f) => Object.entries(a.reduce((m, x) => { for (const k of [f(x)].flat()) m[k] = (m[k] ?? 0) + 1; return m; }, {})).sort((x, y) => y[1] - x[1]);
const orgNames = d.organisations.map(o => o.login);
const summary = orgNames.map(org => {
  const all = repos.filter(r => r.org === org), a = all.filter(r => !r.isArchived), is = issues.filter(i => i.org === org), o = d.organisations.find(x => x.login === org);
  return { org, projectsOpen: o.projectCounts?.open ?? '?', projectsClosed: o.projectCounts?.closed ?? '?', projectsReadable: o.projects !== null,
    repos: all.length, active: a.length, archived: all.length - a.length, private: n(all, r => r.visibility !== 'PUBLIC'), activeForks: n(a, r => r.isFork), empty: n(a, r => r.isEmpty),
    stale: n(a, r => r.stale), botOnly: n(a, r => r.stale === false && r.humanStale !== false), noRelease: n(a, r => !r.releases.totalCount), noReleaseButTags: n(a, r => !r.releases.totalCount && r.refs.totalCount),
    noWorkflow: n(a, r => r.workflows?.length === 0), failing: n(a, r => r.ci === 'failing'), passing: n(a, r => r.ci === 'passing'), ciOther: n(a, r => !['failing', 'passing', 'no workflow'].includes(r.ci)),
    openIssues: a.reduce((s, r) => s + r.openIssues.totalCount, 0), openPrs: a.reduce((s, r) => s + r.openPrs.totalCount, 0),
    recentIssues: is.length, inProject: n(is, i => i.projectItems.totalCount), withStatusHistory: n(is, i => i.statusChanges.totalCount), statusEvents: is.reduce((s, i) => s + i.statusChanges.totalCount, 0),
    inProjectNoHistory: n(is, i => i.projectItems.totalCount && !i.statusChanges.totalCount), unlabelled: n(is, i => !i.labels.nodes.length), typed: n(is, i => i.issueType), reopened: n(is, i => i.reopened.totalCount) };
});
const refs = {};
for (const i of issues) for (const x of i.refs.nodes) {
  const from = x?.source?.repository?.nameWithOwner;
  if (x?.isCrossRepository && from) { const k = `${from} -> ${i.repo}`; refs[k] ??= { from, to: i.repo, refs: 0, closing: 0 }; refs[k].refs++; if (x.willCloseTarget) refs[k].closing++; }
}
const inferred = Object.values(refs).sort((a, b) => b.refs - a.refs);
const labels = {};
for (const r of act) for (const l of r.labels.nodes) { const k = `${r.org}|${l.name.toLowerCase()}`; labels[k] ??= { org: r.org, name: l.name.toLowerCase(), repos: 0, issues: 0 }; labels[k].repos++; labels[k].issues += l.issues.totalCount; }
const labelRows = Object.values(labels).filter(l => l.issues).sort((a, b) => b.issues - a.issues);
const statusLike = labelRows.filter(l => /block|wait|progress|review|ready|hold|todo|to do|done|test|backlog|wont|won't|duplicate|invalid|status/.test(l.name));
const projects = d.organisations.flatMap(o => (o.projects ?? []).map(p => ({ ...p, org: o.login })));

// Open projects only: "linked" is the repository link set on the project, "has items" means its issues or PRs are on the board.
const openProjects = projects.filter(p => !p.closed), rel = new Map();
const relate = (repo, p, kind) => { if (!repo) return; const k = repo + '|' + p.org + '#' + p.number; const x = rel.get(k) ?? { repo, project: p.org + '#' + p.number, title: p.title, linked: false, items: 0 }; kind === 'linked' ? x.linked = true : x.items++; rel.set(k, x); };
for (const p of openProjects) { for (const r of p.repositories.nodes) relate(r?.nameWithOwner, p, 'linked'); for (const i of p.itemList ?? []) relate(i.content?.repository?.nameWithOwner, p, 'item'); }
const relations = [...rel.values()].sort((a, b) => a.repo.localeCompare(b.repo)), related = new Set(relations.map(x => x.repo));
const statuses = {};
for (const p of projects) for (const o of p.fields.nodes.find(f => f.name === 'Status')?.options ?? []) {
  const x = statuses[o.name] ??= { name: o.name, boards: 0, items: 0, issues: 0, closed: 0 }; x.boards++;
  for (const i of p.itemList ?? []) if (i.status?.name === o.name) { x.items++; if (i.type === 'ISSUE') { x.issues++; if (i.content?.state === 'CLOSED') x.closed++; } }
}
const statusRows = Object.values(statuses).sort((a, b) => b.items - a.items);

const s = { projectItems: projects.reduce((m, p) => m + (p.itemList?.length ?? 0), 0), archivedItems: projects.reduce((m, p) => m + n(p.itemList ?? [], i => i.isArchived), 0), activeReposWithoutProject: n(act, r => !related.has(r.nameWithOwner)), statusNames: statusRows.length, asOf: d.startedAt, staleCutoff: cutoff.toISOString(), summary, ci: count(act, r => r.ci), workflowStates: count(act, r => r.states), inferredPairs: inferred.length,
  inferredCrossOrg: n(inferred, x => x.from.split('/')[0] !== x.to.split('/')[0]), failingDetail: (() => {
    const f = act.flatMap(r => (r.workflows ?? []).filter(w => runState(w) === 'failing').map(w => ({ repo: r.nameWithOwner, dependabot: w.path.startsWith('dynamic/dependabot'), recent: asOf - new Date(w.runs[0].createdAt) <= 90 * 864e5 })));
    const repoCount = a => new Set(a.map(x => x.repo)).size, own = f.filter(x => !x.dependabot);
    return { workflows: f.length, dependabot: f.length - own.length, ownWorkflows: own.length, ownRepos: repoCount(own), ownRecentWorkflows: n(own, x => x.recent), ownRecentRepos: repoCount(own.filter(x => x.recent)) };
  })(),
  ticketOnlyRepos: n(act, r => r.isEmpty && r.openIssues.totalCount), importedIssues: labelRows.filter(l => l.name === 'imported').reduce((s, l) => s + l.issues, 0),
  externalOrgs: [...new Set(inferred.flatMap(x => [x.from, x.to]).map(x => x.split('/')[0]))].filter(x => !orgNames.includes(x)),
  closedIssues: n(issues, i => i.state === 'CLOSED'), closedWith2PlusStatusChanges: n(issues, i => i.state === 'CLOSED' && i.statusChanges.totalCount >= 2), closedWithoutStatusChange: n(issues, i => i.state === 'CLOSED' && !i.statusChanges.totalCount), inMultipleProjects: n(issues, i => i.projectItems.totalCount > 1),
  truncated: { issueRefs: n(issues, i => i.refs.totalCount > 20), labels: n(repos, r => r.labels.totalCount > 100) },
  issueTypes: count(issues, i => i.issueType?.name ?? '(none)'), closedReasons: count(issues.filter(i => i.state === 'CLOSED'), i => i.stateReason ?? '(none)'), gaps: d.gaps.length };
writeFileSync('discovery-output/summary.json', JSON.stringify(s, null, 1));

const md = [`# Discovery inventory (local, do not commit)`, `Collected ${d.startedAt} to ${d.finishedAt}. Stale means last default-branch commit before ${day(s.staleCutoff)}. Issue analysis covers issues updated since ${day(d.issuesSince)}.`,
  '## Organisation summary', table(Object.keys(summary[0]), summary.map(x => Object.values(x))),
  '## Data gaps', table(['Where', 'What'], d.gaps.map(g => [g.where, g.what])),
  '## Projects V2', projects.length ? table(['Org', 'No.', 'Title', 'Closed', 'Items', 'Linked repos', 'Status options'], projects.map(p => [p.org, p.number, p.title, p.closed, p.items.totalCount, p.repositories.nodes.map(r => r?.nameWithOwner).join(', ') || 'none', p.fields.nodes.find(f => f.name === 'Status')?.options?.map(o => `${o.name} (${p.itemList?.filter(i => i.status?.name === o.name).length ?? '?'})`).join(', ') ?? 'no Status field'])) : '_Not readable: the token lacks `read:project`. See Data gaps._',
  '## Status values', table(['Status', 'Projects', 'Items', 'Issues', 'Of which closed'], statusRows.map(x => [x.name, x.boards, x.items, x.issues, x.closed])),
  '## Project-repository relationships from GitHub (open projects)', table(['Repository', 'Project', 'Title', 'Linked on project', 'Items on board'], relations.map(x => [x.repo, x.project, x.title, x.linked, x.items])),
  '## Inferred repository relationships (cross-repository references, unconfirmed)', table(['From', 'To', 'References', 'Closing'], inferred.map(x => [x.from, x.to, x.refs, x.closing])),
  ...[['Active repositories', act], ['Archived repositories', repos.filter(r => r.isArchived)]].flatMap(([t, rs]) => [`## ${t}`, table(['Repository', 'Visibility', 'Fork', 'Language', 'Default branch', 'Last commit', 'Last human commit (of last 30)', 'Stale', 'Open issues', 'Open PRs', 'Latest release', 'Tags', 'CI', 'Workflows', 'Open projects'],
    rs.map(r => [r.nameWithOwner, r.visibility, r.isFork, r.primaryLanguage?.name, r.defaultBranchRef?.name ?? 'none', day(r.lastCommit), day(r.lastHumanCommit), r.stale ?? 'unknown', r.openIssues.totalCount, r.openPrs.totalCount, r.releases.nodes.find(x => x.isLatest)?.tagName ?? 'none', r.refs.totalCount, r.isArchived ? 'not collected' : r.ci, r.workflows?.length ?? 'unknown', projects.length ? (relations.filter(x => x.repo === r.nameWithOwner).map(x => x.project).join(', ') || 'none') : 'not readable']))]),
  '## Failing workflows on the default branch', table(['Repository', 'Workflow', 'Latest run', 'Event', 'Link'], act.flatMap(r => r.workflows?.filter(w => runState(w) === 'failing').map(w => [r.nameWithOwner, w.name, day(w.runs[0].createdAt), w.runs[0].event, w.runs[0].url]) ?? [])),
  '## Labels in use on issues', table(['Org', 'Label', 'Repositories', 'Issues'], labelRows.map(l => [l.org, l.name, l.repos, l.issues])),
].join('\n\n');
writeFileSync('discovery-output/inventory.md', md + '\n');
console.log(JSON.stringify(s));
console.log('INFERRED', inferred.slice(0, 22).map(x => `${x.from}>${x.to}:${x.refs}/${x.closing}`).join('\n'));
console.log('STATUSLIKE', statusLike.slice(0, 45).map(l => `${l.org}:${l.name}:${l.repos}r:${l.issues}i`).join('; '));
console.log('TOPLABELS', labelRows.slice(0, 35).map(l => `${l.org}:${l.name}:${l.issues}`).join('; '));
console.log('TOP ISSUE REPOS', [...act].sort((a, b) => b.openIssues.totalCount - a.openIssues.totalCount).slice(0, 12).map(r => `${r.nameWithOwner}:${r.openIssues.totalCount}`).join('; '));
console.log('PRIVATE', repos.filter(r => r.visibility !== 'PUBLIC').length, 'DISABLED-ISSUES', n(act, r => !r.hasIssuesEnabled), 'EMPTY', act.filter(r => r.isEmpty).length);

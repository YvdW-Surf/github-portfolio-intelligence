// Read-only GitHub discovery probe (Phase 1). Not application code.
// Usage: node tools/discovery/discover.mjs [org ...]      (default: all orgs of the gh login)
// Uses the GitHub CLI login. The token stays in memory and is never written or logged.
// Every failed call is recorded in `gaps`; nothing is dropped silently.
import { execFileSync } from 'node:child_process';
import { mkdirSync, writeFileSync } from 'node:fs';

const token = execFileSync('gh', ['auth', 'token'], { encoding: 'utf8' }).trim();
const headers = { authorization: `Bearer ${token}`, accept: 'application/vnd.github+json',
  'x-github-api-version': '2022-11-28', 'user-agent': 'portfolio-discovery' };
const started = new Date();
const since = new Date(Date.UTC(started.getUTCFullYear() - 1, started.getUTCMonth(), started.getUTCDate())).toISOString();
const gaps = [];
const stats = { rest: 0, graphql: 0, graphqlCost: 0, retries: 0 };
const gap = (where, what) => gaps.push({ where, what: String(what).slice(0, 300) });

// Global concurrency cap, well below GitHub's secondary limit of 100 concurrent requests.
let active = 0; const queue = [];
const slot = async fn => {
  if (active >= 16) await new Promise(r => queue.push(r)); else active++;
  try { return await fn(); } finally { const next = queue.shift(); next ? next() : active--; }
};
const sleep = ms => new Promise(r => setTimeout(r, ms));

async function call(url, init = {}) {
  for (let attempt = 0; ; attempt++) {
    let res, err;
    try { res = await slot(async () => { const r = await fetch(url, { ...init, headers, signal: AbortSignal.timeout(30000) }); return { status: r.status, headers: r.headers, text: await r.text() }; }); }
    catch (e) { err = e; }
    const limited = res && (res.status === 429 || (res.status === 403 && /rate limit/i.test(res.text)));
    if ((err || res.status >= 500 || limited) && attempt < 4) {
      stats.retries++;
      await sleep(Math.min(Number(res?.headers.get('retry-after') ?? 0) * 1000 || 1000 * 2 ** attempt, 60000));
      continue;
    }
    if (err) throw err;
    return res;
  }
}
async function rest(path) {
  stats.rest++;
  const r = await call(`https://api.github.com/${path}`);
  if (r.status !== 200) throw new Error(`HTTP ${r.status} ${path}: ${r.text.slice(0, 150)}`);
  return JSON.parse(r.text);
}
async function restAll(path, pick = x => x) {
  const out = [];
  for (let page = 1; ; page++) {
    const items = pick(await rest(`${path}${path.includes('?') ? '&' : '?'}per_page=100&page=${page}`));
    out.push(...items);
    if (items.length < 100) return out;
  }
}
async function gql(query, variables, where) {
  stats.graphql++;
  const r = await call('https://api.github.com/graphql', { method: 'POST', body: JSON.stringify({ query, variables }) });
  let body; try { body = JSON.parse(r.text); } catch { throw new Error(`GraphQL HTTP ${r.status} at ${where}`); }
  stats.graphqlCost += body.data?.rateLimit?.cost ?? 0;
  if (body.errors) {
    const msg = [...new Set(body.errors.map(e => `${e.type ?? 'ERROR'}: ${e.message}`))].join(' | ');
    if (!body.data) throw new Error(msg);
    gap(where, msg);
  }
  return body.data;
}
async function pages(query, variables, pick, where) {
  const out = []; let after = null;
  do {
    const conn = pick(await gql(query, { ...variables, after }, where));
    if (!conn) { gap(where, 'connection returned null'); break; }
    out.push(...conn.nodes.filter(Boolean));
    if (conn.nodes.some(n => !n)) gap(where, 'null nodes returned (inaccessible items)');
    after = conn.pageInfo.hasNextPage ? conn.pageInfo.endCursor : null;
  } while (after);
  return out;
}

const REPOS = `query($org:String!,$after:String){rateLimit{cost} organization(login:$org){repositories(first:20,after:$after,orderBy:{field:NAME,direction:ASC}){pageInfo{hasNextPage endCursor} nodes{
 id databaseId name nameWithOwner description url createdAt updatedAt pushedAt isArchived archivedAt isFork isEmpty visibility hasIssuesEnabled
 primaryLanguage{name} repositoryTopics(first:20){nodes{topic{name}}}
 defaultBranchRef{name target{... on Commit{oid committedDate history(first:30){nodes{committedDate author{name user{login}}}}}}}
 openIssues:issues(states:OPEN){totalCount} closedIssues:issues(states:CLOSED){totalCount}
 openPrs:pullRequests(states:OPEN){totalCount} mergedPrs:pullRequests(states:MERGED){totalCount}
 releases(first:10,orderBy:{field:CREATED_AT,direction:DESC}){totalCount nodes{name tagName publishedAt createdAt isPrerelease isDraft isLatest}}
 refs(refPrefix:"refs/tags/",first:1,orderBy:{field:TAG_COMMIT_DATE,direction:DESC}){totalCount nodes{name}}
 labels(first:100){totalCount nodes{name issues{totalCount}}} milestones{totalCount}}}}}`;
const ISSUES = `query($owner:String!,$name:String!,$since:DateTime!,$after:String){rateLimit{cost} repository(owner:$owner,name:$name){issues(first:50,after:$after,filterBy:{since:$since}){pageInfo{hasNextPage endCursor} nodes{
 id number state stateReason createdAt closedAt updatedAt issueType{name} labels(first:20){nodes{name}} projectItems(first:1){totalCount}
 statusChanges:timelineItems(itemTypes:[PROJECT_V2_ITEM_STATUS_CHANGED_EVENT]){totalCount}
 reopened:timelineItems(itemTypes:[REOPENED_EVENT]){totalCount}
 refs:timelineItems(first:20,itemTypes:[CROSS_REFERENCED_EVENT]){totalCount nodes{... on CrossReferencedEvent{isCrossRepository willCloseTarget source{__typename ... on Issue{repository{nameWithOwner}} ... on PullRequest{repository{nameWithOwner}}}}}}}}}}`;
const PROJECTS = `query($org:String!,$after:String){rateLimit{cost} organization(login:$org){projectsV2(first:20,after:$after){pageInfo{hasNextPage endCursor} nodes{
 id number title shortDescription url closed public template createdAt updatedAt items(archivedStates:[ARCHIVED,NOT_ARCHIVED]){totalCount} repositories(first:100){totalCount nodes{nameWithOwner}}
 fields(first:50){totalCount nodes{__typename ... on ProjectV2FieldCommon{name dataType} ... on ProjectV2SingleSelectField{id options{id name}} ... on ProjectV2IterationField{configuration{duration}}}}}}}}`;
const ITEMS = `query($id:ID!,$after:String){rateLimit{cost} node(id:$id){... on ProjectV2{items(first:100,after:$after,archivedStates:[ARCHIVED,NOT_ARCHIVED]){pageInfo{hasNextPage endCursor} nodes{
 id type isArchived createdAt updatedAt status:fieldValueByName(name:"Status"){... on ProjectV2ItemFieldSingleSelectValue{name updatedAt}}
 content{... on Issue{id number state repository{nameWithOwner}} ... on PullRequest{id number state repository{nameWithOwner}}}}}}}}`;

const BOT = /\[bot\]|^(renovate|dependabot|github-actions)/i;
const attempt = async (where, fn, fallback) => { try { return await fn(); } catch (e) { gap(where, e.message); return fallback; } };

async function enrich(repo) {
  const full = repo.nameWithOwner, [owner, name] = full.split('/');
  const commits = repo.defaultBranchRef?.target?.history?.nodes ?? [];
  // Reduced to a bot flag here so that no personal names are stored.
  const human = commits.find(c => !BOT.test(c.author?.user?.login ?? '') && !BOT.test(c.author?.name ?? ''));
  repo.lastCommit = repo.defaultBranchRef?.target?.committedDate ?? null;
  repo.lastHumanCommit = human?.committedDate ?? null;
  repo.sampledCommits = commits.length;
  if (repo.defaultBranchRef) delete repo.defaultBranchRef.target.history;

  const [workflows, issues] = await Promise.all([
    attempt(`${full} workflows`, () => restAll(`repos/${full}/actions/workflows`, x => x.workflows), null),
    repo.hasIssuesEnabled && (repo.openIssues.totalCount + repo.closedIssues.totalCount)
      ? attempt(`${full} issues`, () => pages(ISSUES, { owner, name, since }, d => d.repository?.issues, `${full} issues`), null) : [],
  ]);
  repo.recentIssues = issues;
  repo.workflows = workflows?.map(w => ({ id: w.id, name: w.name, path: w.path, state: w.state })) ?? null;
  if (repo.workflows && !repo.isArchived && repo.defaultBranchRef) {
    const branch = encodeURIComponent(repo.defaultBranchRef.name);
    await Promise.all(repo.workflows.filter(w => w.state === 'active').map(w => attempt(`${full} runs ${w.name}`, async () => {
      const d = await rest(`repos/${full}/actions/workflows/${w.id}/runs?branch=${branch}&per_page=10&exclude_pull_requests=true`);
      w.defaultBranchRunCount = d.total_count;
      w.runs = d.workflow_runs.map(r => ({ id: r.id, status: r.status, conclusion: r.conclusion, event: r.event, branch: r.head_branch,
        createdAt: r.created_at, startedAt: r.run_started_at, updatedAt: r.updated_at, attempt: r.run_attempt, url: r.html_url }));
    })));
  }
  return repo;
}

const orgs = process.argv.length > 2 ? process.argv.slice(2) : (await restAll('user/orgs')).map(o => o.login);
const organisations = await Promise.all(orgs.map(async login => {
  const [repos, counts, projects] = await Promise.all([
    attempt(`${login} repositories`, () => pages(REPOS, { org: login }, d => d.organization?.repositories, `${login} repositories`), []),
    attempt(`${login} project counts`, () => gql('query($org:String!){organization(login:$org){open:projectsV2(query:"is:open"){totalCount} closed:projectsV2(query:"is:closed"){totalCount}}}', { org: login }, `${login} project counts`), null),
    attempt(`${login} projects`, async () => {
      const list = await pages(PROJECTS, { org: login }, d => d.organization?.projectsV2, `${login} projects`);
      await Promise.all(list.map(async p => { p.itemList = await attempt(`${login} project ${p.number} items`, () => pages(ITEMS, { id: p.id }, d => d.node?.items, `${login} project ${p.number} items`), null); }));
      return list;
    }, null),
  ]);
  await Promise.all(repos.map(enrich));
  return { login, projectCounts: counts && { open: counts.organization.open.totalCount, closed: counts.organization.closed.totalCount }, projects, repos };
}));

mkdirSync('discovery-output', { recursive: true });
const finished = new Date();
writeFileSync('discovery-output/discovery.json', JSON.stringify({ startedAt: started.toISOString(), finishedAt: finished.toISOString(), issuesSince: since, stats, gaps, organisations }, null, 1));
console.log(JSON.stringify({ seconds: (finished - started) / 1000, stats, gapCount: gaps.length,
  organisations: organisations.map(o => ({ org: o.login, repos: o.repos.length, projects: o.projects?.length ?? 'NOT READABLE', projectCounts: o.projectCounts, recentIssues: o.repos.reduce((n, r) => n + (r.recentIssues?.length ?? 0), 0) })) }, null, 1));
for (const g of gaps.slice(0, 15)) console.log(`GAP ${g.where}: ${g.what.slice(0, 220)}`);

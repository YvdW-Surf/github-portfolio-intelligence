// Checks whether a GitHub App can read what the application needs (backlog item 3.1). Read-only.
// Usage: node tools/github-app-check.mjs <app-id> <path-to-private-key.pem>
// The key is only used in memory to sign a request. Output contains counts, no names of private projects.
import { createSign } from 'node:crypto';
import { readFileSync } from 'node:fs';

const [appId, keyPath] = process.argv.slice(2);
if (!appId || !keyPath) { console.error('Usage: node tools/github-app-check.mjs <app-id> <path-to-private-key.pem>'); process.exit(2); }
const encode = (value) => Buffer.from(JSON.stringify(value)).toString('base64url');
const now = Math.floor(Date.now() / 1000);
const unsigned = `${encode({ alg: 'RS256', typ: 'JWT' })}.${encode({ iat: now - 60, exp: now + 540, iss: appId })}`;
const jwt = `${unsigned}.${createSign('RSA-SHA256').update(unsigned).sign(readFileSync(keyPath), 'base64url')}`;

async function call(path, token, init = {}) {
  const response = await fetch(`https://api.github.com/${path}`, { ...init, signal: AbortSignal.timeout(30_000),
    headers: { authorization: `Bearer ${token}`, accept: 'application/vnd.github+json', 'user-agent': 'portfolio-app-check' } });
  const body = await response.json();
  if (!response.ok) throw new Error(`HTTP ${response.status}: ${body.message}`);
  return body;
}

const query = `query($org:String!){organization(login:$org){projectsV2(first:20,orderBy:{field:UPDATED_AT,direction:DESC}){totalCount nodes{
  fields(first:30){totalCount} items(first:50,archivedStates:[ARCHIVED,NOT_ARCHIVED]){totalCount nodes{type content{__typename ... on Issue{
    timelineItems(first:20,itemTypes:[PROJECT_V2_ITEM_STATUS_CHANGED_EVENT]){nodes{... on ProjectV2ItemStatusChangedEvent{createdAt status previousStatus project{id}}}}}}}}}}}}`;
const needed = { metadata: 'read', contents: 'read', issues: 'read', pull_requests: 'read', actions: 'read', organization_projects: 'read' };

let failed = false;
const report = (ok, text) => { failed ||= !ok; console.log(`${ok ? 'OK  ' : 'FAIL'}  ${text}`); };
try {
  const installations = await call('app/installations?per_page=100', jwt);
  report(installations.length > 0, `App is installed on ${installations.length} organisation(s)`);
  for (const i of installations) {
    console.log(`\n${i.account.login}`);
    for (const [name, level] of Object.entries(needed)) report(!!i.permissions[name], `permission ${name}: ${i.permissions[name] ?? 'missing'} (needs ${level})`);
    const extra = Object.entries(i.permissions).filter(([name, level]) => !needed[name] || level !== 'read').map(([name, level]) => `${name}:${level}`);
    if (extra.length) console.log(`NOTE  more than needed: ${extra.join(', ')}`);
    const { token } = await call(`app/installations/${i.id}/access_tokens`, jwt, { method: 'POST' });
    const { total_count } = await call('installation/repositories?per_page=1', token);
    report(total_count > 0, `repositories readable: ${total_count}`);
    const result = await call('graphql', token, { method: 'POST', body: JSON.stringify({ query, variables: { org: i.account.login } }) });
    if (result.errors) report(false, `GraphQL: ${[...new Set(result.errors.map((e) => e.message))].join(' | ').slice(0, 400)}`);
    const projects = result.data?.organization?.projectsV2;
    report(!!projects?.totalCount, `projects readable: ${projects?.totalCount ?? 0}`);
    const items = projects?.nodes.filter(Boolean).flatMap((p) => p.items.nodes) ?? [];
    const events = items.flatMap((x) => x.content?.timelineItems?.nodes ?? []);
    report(items.length > 0, `project items read: ${items.length}, of which unreadable: ${items.filter((x) => x.type === 'REDACTED').length}`);
    report(events.some((e) => e.status && e.createdAt && e.project), `status changes read: ${events.length}`);
  }
} catch (e) { report(false, e.message); }
console.log(`\n${failed ? 'Not everything works yet. See docs/GITHUB_APP_SETUP.md.' : 'The App can read everything that is needed.'}`);
process.exitCode = failed ? 1 : 0;

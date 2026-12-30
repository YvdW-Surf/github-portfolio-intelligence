// Minimal stand-in for GitHub, used only by the end-to-end tests: sign-in and a little made-up data.
import { createHash, randomUUID } from 'node:crypto';
import { createServer } from 'node:http';

const pending = new Map();
const idOf = (login) => [...login].reduce((h, c) => (h * 31 + c.charCodeAt(0)) % 1_000_000_007, 7);
const user = (login) => ({ id: idOf(login), login, type: 'User' });

const day = '2026-12-01T09:00:00Z';
const total = (totalCount) => ({ totalCount });
const page = (...nodes) => ({ pageInfo: { hasNextPage: false, endCursor: null }, nodes });
const repository = (name, issues) => ({
  id: `R_${name}`, name, nameWithOwner: `demo-organisation/${name}`, description: null, url: `https://github.test/${name}`, visibility: 'PUBLIC', createdAt: day, isArchived: false, isFork: false, isEmpty: false,
  primaryLanguage: { name: 'PHP' }, repositoryTopics: { nodes: [] }, defaultBranchRef: { name: 'main', target: { committedDate: day, history: { nodes: [{ committedDate: day, author: { name: 'Someone', user: null } }] } } },
  openIssues: total(issues), issues: total(issues), openPullRequests: total(0), pullRequests: total(0), releases: total(0), refs: { totalCount: 0, nodes: [] },
});
const issue = { __typename: 'Issue', id: 'I_1', number: 1, title: 'First ticket', url: 'https://github.test/i', state: 'OPEN', createdAt: day, closedAt: null, updatedAt: day, stateReason: null, issueType: null,
  repository: { id: 'R_gateway', nameWithOwner: 'demo-organisation/gateway', visibility: 'PUBLIC' }, labels: { nodes: [] },
  timelineItems: { nodes: [{ isCrossRepository: true, source: { repository: { id: 'R_handbook' } } }] } };
// A child in the other repository, on no board.
const child = { ...issue, id: 'I_2', title: 'Write it down', repository: { id: 'R_handbook', nameWithOwner: 'demo-organisation/handbook', visibility: 'PUBLIC' }, timelineItems: { nodes: [] } };
// Named in a checklist of the first ticket, but no child of it.
const named = { ...child, id: 'I_3', number: 2, title: 'Tell everyone' };
// Two weeks each, counted from today, so that the second one is always running.
const sprint = (id, title, days) => ({ id, title, duration: 14, startDate: new Date(Date.now() + days * 86_400_000).toISOString().slice(0, 10) });
const board = { id: 'P_1', number: 1, title: 'Roadmap', shortDescription: null, url: 'https://github.test/p', public: true, closed: false, updatedAt: day,
  repositories: { totalCount: 0, nodes: [] }, field: { options: [{ name: 'To do' }, { name: 'Done' }] },
  fields: { nodes: [{}, { name: 'Sprint', configuration: { iterations: [sprint('it2', 'Sprint 2', -3)], completedIterations: [sprint('it1', 'Sprint 1', -17)] } }] } };
const answer = (query, { name }) => query.includes('parent{id}') ? { nodes: [{ id: 'I_1', parent: null, blockedBy: { nodes: [] }, body: '- [ ] demo-organisation/handbook#2', repository: { nameWithOwner: 'demo-organisation/gateway' } }, { id: 'I_2', parent: { id: 'I_1' }, blockedBy: { nodes: [] } }, { id: 'I_3', parent: null, blockedBy: { nodes: [] } }] }
  : query.includes('nodes(ids') ? { nodes: [{ id: 'I_1', timelineItems: page({ id: 'E_1', createdAt: day, previousStatus: null, status: 'To do', wasAutomated: false, project: { id: 'P_1' } }) }] }
  : query.includes('projectsV2') ? { organization: { projectsV2: page(board) } }
  : query.includes('{organization') ? { organization: { repositories: page(repository('gateway', 1), repository('handbook', 2)) } }
  : query.includes('node(id') ? { node: { items: page({ id: 'C_1', isArchived: false, createdAt: day, updatedAt: day, fieldValueByName: { name: 'To do' }, iteration: { iterationId: 'it2' }, content: issue }) } }
  : { repository: { issues: name === 'handbook' ? page(child, named) : page(issue) } };

createServer(async (request, response) => {
  const url = new URL(request.url, 'http://localhost:5091');
  const query = url.searchParams;
  const json = (body, status = 200) => response.writeHead(status, { 'content-type': 'application/json' }).end(JSON.stringify(body));
  if (url.pathname === '/login/oauth/authorize') {
    if (query.get('client_id') !== 'e2e-client' || new URL(query.get('redirect_uri')).origin !== 'http://localhost:5081') return json({ message: 'unknown client' }, 400);
    const login = query.get('login');
    if (!login) {
      const hidden = [...query].map(([k, v]) => `<input type="hidden" name="${k}" value="${v.replace(/[&"<]/g, (c) => `&#${c.charCodeAt(0)};`)}">`).join('');
      return response.writeHead(200, { 'content-type': 'text/html' }).end(`<h1>Fake GitHub</h1><form>${hidden}<label>Username <input name="login"></label><button>Continue</button></form>`);
    }
    const code = randomUUID();
    pending.set(code, { login, challenge: query.get('code_challenge') });
    return response.writeHead(302, { location: `${query.get('redirect_uri')}?${new URLSearchParams({ code, state: query.get('state') })}` }).end();
  }
  if (url.pathname === '/login/oauth/access_token') {
    let body = '';
    for await (const chunk of request) body += chunk;
    const form = new URLSearchParams(body);
    const grant = pending.get(form.get('code'));
    pending.delete(form.get('code'));
    const valid = grant && form.get('client_secret') === 'e2e-secret' && createHash('sha256').update(form.get('code_verifier') ?? '').digest('base64url') === grant.challenge;
    return valid ? json({ access_token: `fake_${grant.login}`, token_type: 'bearer' }) : json({ error: 'bad_verification_code' });
  }
  if (request.headers.authorization === 'Bearer e2e-data-token') {
    if (url.pathname === '/graphql') {
      let body = '';
      for await (const chunk of request) body += chunk;
      const { query: text, variables } = JSON.parse(body);
      return json({ data: answer(text, variables) });
    }
    if (url.pathname === '/user') { response.setHeader('x-oauth-scopes', 'repo, read:org, read:project'); return json({ login: 'data-reader' }); }
    if (url.pathname === '/user/orgs') return json([{ id: 1, node_id: 'O_1', login: 'demo-organisation' }]);
    if (url.pathname.endsWith('/actions/workflows')) return json({ workflows: url.pathname.includes('gateway') ? [{ id: 5, name: 'Build', path: '.github/workflows/build.yml', html_url: 'https://github.test/w', state: 'active' }] : [] });
    return json({ workflow_runs: [{ id: 50, status: 'completed', conclusion: 'failure', head_branch: 'main', event: 'push', html_url: 'https://github.test/r', run_started_at: day, created_at: day, updated_at: day }] });
  }
  if (url.pathname === '/user') return json(user(request.headers.authorization.slice('Bearer fake_'.length)));
  const login = url.pathname.match(/^\/users\/([\w-]+)$/)?.[1];
  return login && login !== 'nobody' ? json(user(login)) : json({ message: 'Not Found' }, 404);
}).listen(5091);

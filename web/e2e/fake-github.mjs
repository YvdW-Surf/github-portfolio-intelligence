// Minimal stand-in for GitHub sign-in, used only by the end-to-end tests.
import { createHash, randomUUID } from 'node:crypto';
import { createServer } from 'node:http';

const pending = new Map();
const idOf = (login) => [...login].reduce((h, c) => (h * 31 + c.charCodeAt(0)) % 1_000_000_007, 7);
const user = (login) => ({ id: idOf(login), login, type: 'User' });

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
  if (url.pathname === '/user') return json(user(request.headers.authorization.slice('Bearer fake_'.length)));
  const login = url.pathname.match(/^\/users\/([\w-]+)$/)?.[1];
  return login && login !== 'nobody' ? json(user(login)) : json({ message: 'Not Found' }, 404);
}).listen(5091);

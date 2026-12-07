import { after, before, beforeEach, describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { randomBytes } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { dirname, resolve } from 'node:path';
import { Miniflare, convertV4MiniflareOptions } from 'miniflare';

// Google's token endpoint is simulated: it accepts one known code and returns an ID token for a chosen account.
const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const clientId = '123456789012-abcdefghijklmnop.apps.googleusercontent.com';
const clientSecret = 'GOCSPX-test-secret-value';
const verifier = randomBytes(48).toString('base64url');
const redirectUri = 'http://127.0.0.1:53682/';
type Claims = Record<string, unknown>;
let claims: Claims;
let googleStatus = 200;
const googleCalls: URLSearchParams[] = [];
let mf: Miniflare;
let db: Awaited<ReturnType<Miniflare['getD1Database']>>;

const b64 = (value: unknown) => Buffer.from(JSON.stringify(value)).toString('base64url');
const idToken = (c: Claims) => `${b64({ alg: 'RS256', kid: 'test' })}.${b64(c)}.signature`;
const now = () => Math.floor(Date.now() / 1000);
function person(sub = '110169484474386276334', extra: Claims = {}): Claims {
  return { iss: 'https://accounts.google.com', aud: clientId, azp: clientId, sub, email: 'player@example.com', email_verified: true, name: 'Test Player', iat: now(), exp: now() + 3600, ...extra };
}

function call(path: string, method = 'GET', value?: unknown, token?: string, ip = '198.51.100.20'): Promise<Response> {
  return mf.dispatchFetch('https://catalog.example.test' + path, {
    method, headers: { ...(value === undefined ? {} : { 'Content-Type': 'application/json' }), ...(token ? { Authorization: `Bearer ${token}` } : {}), 'CF-Connecting-IP': ip },
    ...(value === undefined ? {} : { body: JSON.stringify(value) }),
  });
}
async function signIn(code = 'valid-google-code', ip?: string): Promise<{ token: string; user: { name: string; email: string } }> {
  const response = await call('/v1/account/google', 'POST', { code, codeVerifier: verifier, redirectUri }, undefined, ip);
  assert.equal(response.status, 200, await response.clone().text());
  return response.json() as Promise<{ token: string; user: { name: string; email: string } }>;
}
function session(id: string, minutesAgo: number, extra: Record<string, unknown> = {}) {
  const started = new Date(Date.now() - minutesAgo * 60_000);
  return { id, gameTitle: 'First Hand', startedAt: started.toISOString(), endedAt: new Date(started.getTime() + 600_000).toISOString(), status: 'Completed', error: null, device: 'GAMING-PC', ...extra };
}

async function start(bindings: Record<string, string>): Promise<Miniflare> {
  const instance = new Miniflare(convertV4MiniflareOptions({
    scriptPath: resolve(root, 'dist/index.js'), modules: true, compatibilityDate: '2026-11-01', d1Databases: { DB: 'accounts-test' },
    bindings,
    outboundService: async (req: Request) => {
      assert.equal(req.url, 'https://oauth2.googleapis.com/token');
      const form = new URLSearchParams(await req.text());
      googleCalls.push(form);
      if (googleStatus !== 200) return Response.json({ error: 'invalid_grant' }, { status: googleStatus });
      if (form.get('code') !== 'valid-google-code' || form.get('code_verifier') !== verifier) return Response.json({ error: 'invalid_grant' }, { status: 400 });
      return Response.json({ access_token: 'ya29.unused', id_token: idToken(claims), token_type: 'Bearer', expires_in: 3599 });
    },
  }));
  return instance;
}

before(async () => {
  mf = await start({ GOOGLE_CLIENT_ID: clientId, GOOGLE_CLIENT_SECRET: clientSecret });
  db = await mf.getD1Database('DB');
  for (const file of ['0001_catalog.sql', '0002_builds.sql', '0003_accounts.sql'])
    for (const statement of (await readFile(resolve(root, 'migrations', file), 'utf8')).split(';').map(s => s.trim()).filter(Boolean)) await db.prepare(statement).run();
});
after(async () => { if (mf) await mf.dispose(); });
beforeEach(async () => {
  claims = person(); googleStatus = 200; googleCalls.length = 0;
  await db.batch([db.prepare('DELETE FROM session_history'), db.prepare('DELETE FROM user_sessions'), db.prepare('DELETE FROM users'), db.prepare('DELETE FROM auth_attempts')]);
});

describe('Google sign-in', () => {
  it('publishes the public client ID so the app needs no configuration', async () => {
    const config = await (await call('/v1/account/config')).json() as { google: { clientId: string } | null };
    assert.deepEqual(config, { google: { clientId } });
  });

  it('exchanges the code with Google using the server secret and the PKCE verifier, then starts a session', async () => {
    const signedIn = await signIn();
    assert.match(signedIn.token, /^[A-Za-z0-9_-]{43}$/);
    assert.deepEqual(signedIn.user, { name: 'Test Player', email: 'player@example.com' });
    const form = googleCalls[0];
    assert.equal(form.get('client_secret'), clientSecret);
    assert.equal(form.get('client_id'), clientId);
    assert.equal(form.get('redirect_uri'), redirectUri);
    assert.equal(form.get('grant_type'), 'authorization_code');
    const me = await call('/v1/account', 'GET', undefined, signedIn.token);
    assert.deepEqual(await me.json(), { user: { email: 'player@example.com', name: 'Test Player' } });
    // Only a hash of the session token is stored.
    const stored = await db.prepare('SELECT token_hash FROM user_sessions').all<{ token_hash: string }>();
    assert.equal(stored.results.length, 1);
    assert.notEqual(stored.results[0].token_hash, signedIn.token);
  });

  it('signs the same Google account into the same player record on every PC', async () => {
    await signIn();
    claims = person(undefined, { name: 'Renamed Player' });
    const second = await signIn();
    assert.equal(second.user.name, 'Renamed Player');
    assert.equal((await db.prepare('SELECT COUNT(*) AS n FROM users').first<{ n: number }>())!.n, 1);
  });

  it('rejects tokens for another app, from another issuer, expired, or with an unverified email address stored', async () => {
    for (const bad of [person(undefined, { aud: 'other.apps.googleusercontent.com' }), person(undefined, { iss: 'https://evil.example' }), person(undefined, { exp: now() - 5 })]) {
      claims = bad;
      const response = await call('/v1/account/google', 'POST', { code: 'valid-google-code', codeVerifier: verifier, redirectUri });
      assert.equal(response.status, 401, JSON.stringify(bad));
    }
    claims = person('2002', { email_verified: false });
    assert.equal((await signIn()).user.email, '');
  });

  it('turns a refused or expired code into a clear message, and rejects return addresses that are not this PC', async () => {
    const refused = await call('/v1/account/google', 'POST', { code: 'stale-google-code', codeVerifier: verifier, redirectUri });
    assert.equal(refused.status, 401);
    assert.match((await refused.json() as { error: string }).error, /Try again/);
    googleStatus = 500;
    assert.equal((await call('/v1/account/google', 'POST', { code: 'valid-google-code', codeVerifier: verifier, redirectUri })).status, 502);
    for (const redirect of ['http://evil.example:53682/', 'https://127.0.0.1:53682/', 'http://127.0.0.1:80/', 'http://localhost:53682/'])
      assert.equal((await call('/v1/account/google', 'POST', { code: 'valid-google-code', codeVerifier: verifier, redirectUri: redirect })).status, 400, redirect);
    assert.equal((await call('/v1/account/google', 'POST', { code: 'valid-google-code', codeVerifier: 'short', redirectUri })).status, 400);
  });

  it('limits sign-in attempts per IP address', async () => {
    for (let i = 0; i < 20; i++) await call('/v1/account/google', 'POST', { code: 'stale-google-code', codeVerifier: verifier, redirectUri }, undefined, '203.0.113.50');
    assert.equal((await call('/v1/account/google', 'POST', { code: 'valid-google-code', codeVerifier: verifier, redirectUri }, undefined, '203.0.113.50')).status, 429);
    assert.equal((await call('/v1/account/google', 'POST', { code: 'valid-google-code', codeVerifier: verifier, redirectUri }, undefined, '203.0.113.51')).status, 200);
  });

  it('says clearly when the server has no Google client yet', async () => {
    const bare = await start({});
    const bareDb = await bare.getD1Database('DB');
    for (const statement of (await readFile(resolve(root, 'migrations', '0001_catalog.sql'), 'utf8')).split(';').map(s => s.trim()).filter(Boolean)) await bareDb.prepare(statement).run();
    try {
      assert.deepEqual(await (await bare.dispatchFetch('https://catalog.example.test/v1/account/config')).json(), { google: null });
      const response = await bare.dispatchFetch('https://catalog.example.test/v1/account/google', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ code: 'valid-google-code', codeVerifier: verifier, redirectUri }) });
      assert.equal(response.status, 503);
      assert.match((await response.json() as { error: string }).error, /not been set up/);
    } finally { await bare.dispose(); }
  });
});

describe('session history', () => {
  it('requires sign-in', async () => {
    assert.equal((await call('/v1/account/sessions')).status, 401);
    assert.equal((await call('/v1/account/sessions', 'POST', { sessions: [session('a', 1)] }, 'x'.repeat(43))).status, 401);
  });

  it('saves sessions, updates them by id, and returns them newest first', async () => {
    const { token } = await signIn();
    assert.equal((await call('/v1/account/sessions', 'POST', { sessions: [session('old', 60), session('new', 5, { endedAt: null, status: 'Live' })] }, token)).status, 200);
    assert.equal((await call('/v1/account/sessions', 'POST', { sessions: [session('new', 5, { status: 'Completed' })] }, token)).status, 200);
    const { sessions } = await (await call('/v1/account/sessions', 'GET', undefined, token)).json() as { sessions: { id: string; status: string; device: string }[] };
    assert.deepEqual(sessions.map(s => [s.id, s.status]), [['new', 'Completed'], ['old', 'Completed']]);
    assert.equal(sessions[0].device, 'GAMING-PC');
  });

  it("keeps each player's history separate", async () => {
    const first = await signIn();
    await call('/v1/account/sessions', 'POST', { sessions: [session('mine', 1)] }, first.token);
    claims = person('999');
    const second = await signIn();
    const { sessions } = await (await call('/v1/account/sessions', 'GET', undefined, second.token)).json() as { sessions: unknown[] };
    assert.equal(sessions.length, 0);
    assert.equal((await call('/v1/account/sessions/mine', 'DELETE', undefined, second.token)).status, 204);
    const still = await (await call('/v1/account/sessions', 'GET', undefined, first.token)).json() as { sessions: unknown[] };
    assert.equal(still.sessions.length, 1);
  });

  it('validates uploads and caps the batch size', async () => {
    const { token } = await signIn();
    for (const bad of [{ sessions: [] }, { sessions: Array.from({ length: 51 }, (_, i) => session('s' + i, i)) }, { sessions: [session('../x', 1)] },
      { sessions: [session('a', 1, { startedAt: 'yesterday' })] }, { sessions: [session('a', 1, { gameTitle: 'x'.repeat(121) })] }, { sessions: [session('a', 1, { status: '' })] }])
      assert.equal((await call('/v1/account/sessions', 'POST', bad, token)).status, 400, JSON.stringify(bad).slice(0, 80));
  });

  it('deletes one session, and signing out ends only that sign-in', async () => {
    const { token } = await signIn();
    const other = await signIn();
    await call('/v1/account/sessions', 'POST', { sessions: [session('a', 2), session('b', 1)] }, token);
    assert.equal((await call('/v1/account/sessions/a', 'DELETE', undefined, token)).status, 204);
    assert.equal((await call('/v1/account/logout', 'POST', undefined, token)).status, 204);
    assert.equal((await call('/v1/account/sessions', 'GET', undefined, token)).status, 401);
    const { sessions } = await (await call('/v1/account/sessions', 'GET', undefined, other.token)).json() as { sessions: { id: string }[] };
    assert.deepEqual(sessions.map(s => s.id), ['b']);
  });

  it('deletes the account with all its history and sign-ins', async () => {
    const { token } = await signIn();
    await call('/v1/account/sessions', 'POST', { sessions: [session('a', 2)] }, token);
    assert.equal((await call('/v1/account', 'DELETE', undefined, token)).status, 204);
    for (const table of ['users', 'user_sessions', 'session_history'])
      assert.equal((await db.prepare(`SELECT COUNT(*) AS n FROM ${table}`).first<{ n: number }>())!.n, 0, table);
  });

  it('serves a privacy page that says what is stored', async () => {
    const page = await (await call('/privacy')).text();
    assert.match(page, /session history/);
    assert.match(page, /Delete account and history/);
  });
});

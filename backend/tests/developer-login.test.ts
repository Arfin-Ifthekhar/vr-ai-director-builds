import { after, before, beforeEach, describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { randomBytes } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { dirname, resolve } from 'node:path';
import { Miniflare, convertV4MiniflareOptions } from 'miniflare';
// @ts-expect-error plain ESM helper shared with scripts/set-developer-login.mjs
import { hashDeveloperPassword, passwordProblem, usernameProblem } from '../scripts/developer-password.mjs';

const backendRoot = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const pepper = randomBytes(32).toString('base64url');
const password = 'blue kart on the third lap';
let mf: Miniflare;
let db: Awaited<ReturnType<Miniflare['getD1Database']>>;

function login(username: string, pass: string, ip = '198.51.100.7'): Promise<Response> {
  return mf.dispatchFetch('https://catalog.example.test/v1/creator/login', {
    method: 'POST', headers: { 'Content-Type': 'application/json', 'CF-Connecting-IP': ip },
    body: JSON.stringify({ username, password: pass }),
  });
}

before(async () => {
  mf = new Miniflare(convertV4MiniflareOptions({
    scriptPath: resolve(backendRoot, 'dist/index.js'), modules: true, compatibilityDate: '2026-11-01',
    d1Databases: { DB: 'developer-login-test' },
    bindings: { CREATOR_USERNAME: 'arfin', CREATOR_PASSWORD_HASH: hashDeveloperPassword(password, pepper), AUTH_PEPPER: pepper },
  }));
  db = await mf.getD1Database('DB');
  const migration = await readFile(resolve(backendRoot, 'migrations/0001_catalog.sql'), 'utf8');
  for (const statement of migration.split(';').map(s => s.trim()).filter(Boolean)) await db.prepare(statement).run();
});
after(async () => { if (mf) await mf.dispose(); });
beforeEach(async () => { await db.batch([db.prepare('DELETE FROM creator_sessions'), db.prepare('DELETE FROM auth_attempts')]); });

describe('developer login with a chosen password (PBKDF2)', () => {
  it('accepts the password hashed by the setup script and issues a session', async () => {
    const response = await login('arfin', password);
    assert.equal(response.status, 200, await response.clone().text());
    const data = await response.json() as { token: string };
    assert.match(data.token, /^[A-Za-z0-9_-]{43}$/);
  });

  it('treats the username case-insensitively and ignores surrounding spaces', async () => {
    assert.equal((await login('  ARFIN ', password)).status, 200);
  });

  it('rejects a wrong password or username with a developer-worded error', async () => {
    const wrong = await login('arfin', password + '!');
    assert.equal(wrong.status, 401);
    assert.match((await wrong.json() as { error: string }).error, /Developer login failed/);
    assert.equal((await login('someone', password, '198.51.100.8')).status, 401);
  });

  it('caps attempts across all IPs, not only per IP', async () => {
    for (let i = 0; i < 100; i++) await login('arfin', 'wrong-password-' + i, `203.0.113.${i % 250}`);
    const blocked = await login('arfin', password, '192.0.2.200');
    assert.equal(blocked.status, 429);
  });
});

describe('setup script validation', () => {
  it('rejects weak passwords and invalid usernames', () => {
    assert.ok(passwordProblem('short', 'arfin'));
    assert.ok(passwordProblem('arfin-is-the-best', 'arfin'));
    assert.ok(passwordProblem('aaaaaaaaaaaaaaaa', 'arfin'));
    assert.equal(passwordProblem(password, 'arfin'), null);
    assert.ok(usernameProblem('a'));
    assert.ok(usernameProblem('has space'));
    assert.equal(usernameProblem('Arfin.Dev'), null);
  });
});

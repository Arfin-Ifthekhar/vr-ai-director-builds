import { after, before, beforeEach, describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { createHash, createHmac, randomBytes } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { dirname, resolve } from 'node:path';
import { Miniflare, convertV4MiniflareOptions } from 'miniflare';
import { deriveGame, parseRepository } from '../src/builds';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const username = 'dev', password = randomBytes(32).toString('base64url'), pepper = randomBytes(48).toString('base64url');
const builderToken = randomBytes(32).toString('base64url');
const buildsRepo = 'owner/vr-ai-director-builds';
const dispatched: { url: string; auth: string | null; body: any }[] = [];
let dispatchStatus = 204;
let mf: Miniflare;
let db: Awaited<ReturnType<Miniflare['getD1Database']>>;

function request(path: string, method = 'GET', value?: unknown, token?: string): Promise<Response> {
  return mf.dispatchFetch('https://catalog.example.test' + path, {
    method, headers: { ...(value === undefined ? {} : { 'Content-Type': 'application/json' }), ...(token ? { Authorization: `Bearer ${token}` } : {}), 'CF-Connecting-IP': '198.51.100.9' },
    ...(value === undefined ? {} : { body: JSON.stringify(value) }),
  });
}
async function login(): Promise<string> {
  const response = await request('/v1/creator/login', 'POST', { username, password });
  assert.equal(response.status, 200);
  return (await response.json() as { token: string }).token;
}
async function startFirstHand(token: string) {
  const response = await request('/v1/creator/builds', 'POST', { repository: 'https://github.com/oculus-samples/Unity-FirstHand' }, token);
  assert.equal(response.status, 202, await response.clone().text());
  return response.json() as Promise<{ id: string; gameId: string; title: string; status: string }>;
}
function manifest(gameId = 'firsthand', overrides: Record<string, unknown> = {}) {
  return {
    schemaVersion: 1, id: gameId, title: 'First Hand', description: 'Automatic build', version: '2026.11.18-abc1234', engine: 'unity-mono', integration: 'built-in',
    coverUrl: 'https://opengraph.githubassets.com/abc1234/oculus-samples/Unity-FirstHand', websiteUrl: 'https://github.com/oculus-samples/Unity-FirstHand',
    gameArchive: { url: `https://github.com/${buildsRepo}/releases/download/${gameId}-abc1234/${gameId}-win64.zip`, sha256: 'a'.repeat(64), destination: '', maximumBytes: 123456 },
    executablePath: `${gameId}.exe`, executableSha256: 'b'.repeat(64), adapterId: gameId, integrationPackages: [],
    compatibility: 'unverified', compatibilityNotes: 'Automatic build', ...overrides,
  };
}

before(async () => {
  mf = new Miniflare(convertV4MiniflareOptions({
    scriptPath: resolve(root, 'dist/index.js'), modules: true, compatibilityDate: '2026-11-01', d1Databases: { DB: 'builds-test' },
    bindings: {
      CREATOR_USERNAME: username, CREATOR_PASSWORD_HASH: createHmac('sha256', pepper).update(`creator-password\0${username}\0${password}`).digest('hex'), AUTH_PEPPER: pepper,
      BUILDS_REPO: buildsRepo, GITHUB_DISPATCH_TOKEN: 'github_pat_test', BUILDER_TOKEN_HASH: createHash('sha256').update(builderToken).digest('hex'),
    },
    outboundService: async (req: Request) => {
      dispatched.push({ url: req.url, auth: req.headers.get('authorization'), body: await req.json() });
      return new Response(null, { status: dispatchStatus });
    },
  }));
  db = await mf.getD1Database('DB');
  for (const file of ['0001_catalog.sql', '0002_builds.sql'])
    for (const statement of (await readFile(resolve(root, 'migrations', file), 'utf8')).split(';').map(s => s.trim()).filter(Boolean)) await db.prepare(statement).run();
});
after(async () => { if (mf) await mf.dispose(); });
beforeEach(async () => {
  dispatched.length = 0; dispatchStatus = 204;
  await db.batch([db.prepare('DELETE FROM builds'), db.prepare('DELETE FROM games'), db.prepare('DELETE FROM creator_sessions'), db.prepare('DELETE FROM auth_attempts')]);
});

describe('repository input', () => {
  it('accepts owner/name and github.com links, and derives a friendly id and title', () => {
    assert.deepEqual(parseRepository('oculus-samples/Unity-FirstHand'), { repository: 'oculus-samples/Unity-FirstHand', ref: '' });
    assert.deepEqual(parseRepository('https://github.com/oculus-samples/Unity-NorthStar.git'), { repository: 'oculus-samples/Unity-NorthStar', ref: '' });
    assert.deepEqual(parseRepository('https://github.com/icosa-foundation/open-brush/tree/v2.32.0'), { repository: 'icosa-foundation/open-brush', ref: 'v2.32.0' });
    assert.deepEqual(deriveGame('oculus-samples/Unity-FirstHand'), { gameId: 'firsthand', title: 'First Hand' });
    assert.deepEqual(deriveGame('oculus-samples/Unity-NorthStar'), { gameId: 'northstar', title: 'North Star' });
    for (const bad of ['../etc/passwd', 'owner/repo;rm -rf', 'https://evil.example/owner/repo', 'owner', '', 'a/b/c'])
      assert.throws(() => parseRepository(bad), undefined, bad);
  });
});

describe('automatic builds', () => {
  it('requires a developer login to start or list builds', async () => {
    assert.equal((await request('/v1/creator/builds', 'POST', { repository: 'oculus-samples/Unity-FirstHand' })).status, 401);
    assert.equal((await request('/v1/creator/builds')).status, 401);
  });

  it('starts the GitHub workflow with validated inputs and lists the build', async () => {
    const token = await login();
    const build = await startFirstHand(token);
    assert.equal(build.gameId, 'firsthand');
    assert.equal(build.title, 'First Hand');
    assert.equal(build.status, 'queued');
    assert.equal(dispatched.length, 1);
    assert.equal(dispatched[0].url, `https://api.github.com/repos/${buildsRepo}/actions/workflows/build-game.yml/dispatches`);
    assert.equal(dispatched[0].auth, 'Bearer github_pat_test');
    assert.deepEqual(dispatched[0].body, { ref: 'main', inputs: { build_id: build.id, repository: 'oculus-samples/Unity-FirstHand', ref: '', game_id: 'firsthand', title: 'First Hand' } });
    const list = await (await request('/v1/creator/builds', 'GET', undefined, token)).json() as { builds: { id: string }[] };
    assert.deepEqual(list.builds.map(b => b.id), [build.id]);
  });

  it('marks the build failed when GitHub refuses to start it', async () => {
    const token = await login();
    dispatchStatus = 404;
    const response = await request('/v1/creator/builds', 'POST', { repository: 'oculus-samples/Unity-FirstHand' }, token);
    assert.equal(response.status, 502);
    const list = await (await request('/v1/creator/builds', 'GET', undefined, token)).json() as { builds: { status: string }[] };
    assert.equal(list.builds[0].status, 'failed');
  });

  it('limits how many builds can run at once', async () => {
    const token = await login();
    for (let i = 0; i < 3; i++) await startFirstHand(token);
    assert.equal((await request('/v1/creator/builds', 'POST', { repository: 'oculus-samples/Unity-NorthStar' }, token)).status, 429);
  });

  it('accepts status reports only with the builder token and keeps the first final status', async () => {
    const build = await startFirstHand(await login());
    const path = `/v1/builder/builds/${build.id}/status`;
    assert.equal((await request(path, 'POST', { status: 'building' })).status, 401);
    assert.equal((await request(path, 'POST', { status: 'building' }, randomBytes(32).toString('base64url'))).status, 401);
    assert.equal((await request(path, 'POST', { status: 'failed', message: 'Licence NOASSERTION is not allowed', runUrl: `https://github.com/${buildsRepo}/actions/runs/1` }, builderToken)).status, 204);
    assert.equal((await request(path, 'POST', { status: 'failed', message: 'generic' }, builderToken)).status, 204);
    assert.equal((await request(path, 'POST', { status: 'building' }, builderToken)).status, 204);
    const row = await db.prepare('SELECT status, message, run_url FROM builds WHERE id=?').bind(build.id).first<{ status: string; message: string; run_url: string }>();
    assert.deepEqual(row, { status: 'failed', message: 'Licence NOASSERTION is not allowed', run_url: `https://github.com/${buildsRepo}/actions/runs/1` });
    assert.equal((await request(path, 'POST', { status: 'published' }, builderToken)).status, 400);
  });

  it('publishes a matching build as Unverified and refuses anything that does not match', async () => {
    const token = await login();
    const build = await startFirstHand(token);
    const send = (m: unknown) => request('/v1/builder/games', 'POST', { buildId: build.id, manifest: m }, builderToken);
    assert.equal((await request('/v1/builder/games', 'POST', { buildId: build.id, manifest: manifest() })).status, 401);
    assert.equal((await send(manifest('firsthand', { gameArchive: { url: 'https://example.com/evil.zip', sha256: 'a'.repeat(64), destination: '', maximumBytes: 1 } }))).status, 400);
    assert.equal((await send(manifest('firsthand', { compatibility: 'supported' }))).status, 400);
    assert.equal((await send(manifest('northstar'))).status, 400);
    assert.equal((await send(manifest('firsthand', { integration: 'bepinex' }))).status, 400);
    assert.equal((await send(manifest())).status, 201);
    assert.equal((await send(manifest())).status, 409, 'a finished build cannot publish twice');
    const catalog = await (await request('/v1/catalog')).json() as { games: any[] };
    assert.equal(catalog.games.length, 1);
    assert.equal(catalog.games[0].integration, 'built-in');
    assert.equal(catalog.games[0].compatibility, 'unverified');
    const list = await (await request('/v1/creator/builds', 'GET', undefined, token)).json() as { builds: { status: string }[] };
    assert.equal(list.builds[0].status, 'published');
  });

  it('lets a developer mark a built game Supported, and older games keep their own rules', async () => {
    const token = await login();
    const build = await startFirstHand(token);
    assert.equal((await request('/v1/builder/games', 'POST', { buildId: build.id, manifest: manifest() }, builderToken)).status, 201);
    assert.equal((await request('/v1/creator/games/firsthand/compatibility', 'POST', { compatibility: 'supported' })).status, 401);
    assert.equal((await request('/v1/creator/games/firsthand/compatibility', 'POST', { compatibility: 'supported', notes: 'Tested on Quest 3 over Link.' }, token)).status, 200);
    const game = (await (await request('/v1/catalog')).json() as { games: any[] }).games[0];
    assert.equal(game.compatibility, 'supported');
    assert.equal(game.compatibilityNotes, 'Tested on Quest 3 over Link.');
    assert.equal((await request('/v1/creator/games/missing/compatibility', 'POST', { compatibility: 'supported' }, token)).status, 404);
    // A hand-published loader-based game without packages still cannot be marked Supported.
    await db.prepare('INSERT INTO games(id,manifest,created_at) VALUES(?,?,0)').bind('legacy', JSON.stringify({ ...manifest('legacy'), integration: undefined })).run();
    assert.equal((await request('/v1/creator/games/legacy/compatibility', 'POST', { compatibility: 'supported' }, token)).status, 400);
  });
  it('lets a Game Builder rebuild replace a built-in game, but never a loader-based one', async () => {
    const token = await login();
    const add = (m: unknown) => request('/v1/creator/games', 'POST', m, token);
    assert.equal((await add(manifest('firsthand', { gameArchive: { url: 'https://github.com/x/y/releases/download/a/firsthand-win64.zip', sha256: 'a'.repeat(64), destination: '', maximumBytes: 10 } }))).status, 201);
    assert.equal((await request('/v1/creator/games/firsthand/compatibility', 'POST', { compatibility: 'supported' }, token)).status, 200);
    const rebuilt = await add(manifest('firsthand', { version: '2026.12.01-def5678', gameArchive: { url: 'https://github.com/x/y/releases/download/b/firsthand-win64.zip', sha256: 'c'.repeat(64), destination: '', maximumBytes: 10 } }));
    assert.equal(rebuilt.status, 200);
    const game = (await (await request('/v1/catalog')).json() as { games: any[] }).games.find(g => g.id === 'firsthand');
    assert.equal(game.version, '2026.12.01-def5678');
    assert.equal(game.compatibility, 'unverified', 'a new build must be tested again');
    await db.prepare('INSERT INTO games(id,manifest,created_at) VALUES(?,?,0)').bind('karting', JSON.stringify({ ...manifest('karting'), integration: 'bepinex' })).run();
    assert.equal((await add(manifest('karting'))).status, 409);
  });
});

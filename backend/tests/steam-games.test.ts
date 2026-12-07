import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { existsSync, readFileSync } from 'node:fs';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { dirname, resolve } from 'node:path';
import { parseManifest } from '../src/manifest';
import { download, integrationFiles } from '../src/downloads';

const here = dirname(fileURLToPath(import.meta.url));
const assetsRoot = resolve(here, '../../delivery-assets');
const games = JSON.parse(readFileSync(resolve(here, '../catalog/steam-games.json'), 'utf8')) as Record<string, unknown>[];
const assets = {
  async fetch(input: RequestInfo | URL, init?: RequestInit): Promise<Response> {
    const request = new Request(input, init);
    const path = resolve(assetsRoot, '.' + new URL(request.url).pathname);
    if (!path.startsWith(assetsRoot) || !existsSync(path)) return new Response('missing', { status: 404 });
    return new Response(request.method === 'HEAD' ? null : await readFile(path));
  },
} as unknown as Fetcher;

describe('Steam games in the catalog', () => {
  it('lists six Mono PC VR games that pass the catalog checks', () => {
    assert.deepEqual(games.map(g => g.id), ['h3vr', 'vtol-vr', 'blade-and-sorcery', 'green-hell-vr', 'ancient-dungeon-vr', 'gorilla-tag']);
    for (const game of games) {
      const parsed = parseManifest(game);
      assert.equal(parsed.integration, 'steam');
      assert.equal(parsed.engine, 'unity-mono');
      assert.equal(parsed.compatibility, 'unverified', 'untested games must not claim Supported');
      assert.equal(parsed.gameArchive.url, '');
      assert.equal(parsed.integrationPackages.length, 2);
    }
  });

  it('serves the director plugin with the hash the entries pin', async () => {
    const plugin = games[0].integrationPackages as { url: string; sha256: string }[];
    const name = plugin[1].url.split('/').pop()!;
    assert.ok(name in integrationFiles);
    const response = await download(new Request('https://site.test/downloads/' + name), undefined, assets);
    assert.equal(response.status, 200);
    const bytes = new Uint8Array(await response.arrayBuffer());
    assert.equal(createHash('sha256').update(bytes).digest('hex'), plugin[1].sha256);
  });

  it('rejects Steam entries that host files, claim IL2CPP or lack an app ID', () => {
    const base = games[0];
    for (const change of [
      { steamAppId: 'abc' }, { steamAppId: '' }, { engine: 'unity-il2cpp' }, { executableSha256: 'a'.repeat(64) },
      { gameArchive: { url: 'https://example.com/game.zip', sha256: 'a'.repeat(64), destination: '', maximumBytes: 10 } },
      { integrationPackages: [] }, { executablePath: '../evil.exe' },
    ]) assert.throws(() => parseManifest({ ...base, ...change }), JSON.stringify(change));
    assert.throws(() => parseManifest({ ...base, integration: 'bepinex' }));
  });
});

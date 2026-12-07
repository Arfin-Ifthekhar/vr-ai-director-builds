import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { existsSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, resolve } from 'node:path';
import { download } from '../src/downloads';
import { appRelease } from '../src/release';
import files from '../src/release-files.json';

// Serves the real staged files in delivery-assets the way the ASSETS binding does.
const assetsRoot = resolve(dirname(fileURLToPath(import.meta.url)), '../../delivery-assets');
const assets = {
  async fetch(input: RequestInfo | URL, init?: RequestInit): Promise<Response> {
    const request = new Request(input, init);
    const path = resolve(assetsRoot, '.' + new URL(request.url).pathname);
    if (!path.startsWith(assetsRoot) || !existsSync(path)) return new Response('missing', { status: 404 });
    return new Response(request.method === 'HEAD' ? null : await readFile(path));
  },
} as unknown as Fetcher;
const published = readFileSync(resolve(assetsRoot, 'SHA256SUMS'), 'utf8');
const get = (name: string, init: RequestInit = {}) => download(new Request('https://site.test/downloads/' + name, init), undefined, assets);

describe('static release downloads from delivery-assets', () => {
  for (const entry of files.split) {
    it(`rejoins ${entry.name} into exactly the published file`, async () => {
      const response = await get(entry.name);
      assert.equal(response.status, 200);
      assert.equal(response.headers.get('content-length'), String(entry.size));
      assert.ok((response.headers.get('content-disposition') || '').includes(`filename="${entry.name}"`));
      const hash = createHash('sha256');
      let total = 0;
      for await (const chunk of response.body as unknown as AsyncIterable<Uint8Array>) { hash.update(chunk); total += chunk.length; }
      assert.equal(total, entry.size);
      assert.ok(published.includes(`${hash.digest('hex')}  ${entry.name}`), `${entry.name} does not match SHA256SUMS`);
    });
  }

  it('points the update check at the published installer', () => {
    assert.equal(appRelease.downloadUrl?.endsWith('/downloads/' + files.installer), true);
    assert.ok(published.includes(`${appRelease.sha256}  ${files.installer}`));
  });

  it('serves the developer kit, Game Builder and checksums, and nothing else', async () => {
    const kit = await get(files.developerKit, { method: 'HEAD' });
    assert.equal(kit.status, 200);
    assert.equal(kit.headers.get('content-type'), 'application/zip');
    assert.equal((await get(files.gameBuilder, { method: 'HEAD' })).status, 200);
    // The source and its dependencies are only inside the kit now.
    assert.equal((await get(files.installer.replace('Setup-', 'Source-').replace('.exe', '.zip'))).status, 404);
    const sums = await (await get('SHA256SUMS')).text();
    assert.ok(sums.includes(`  ${files.developerKit}`));
    assert.ok(sums.includes(`${appRelease.sha256}  ${files.installer}`));
    assert.equal((await get('VR-AI-Detector-Setup-0.1.1.exe')).status, 404);
    assert.equal((await get('setup-0.2.0.000')).status, 404);
    // A Range request on a joined file gets the whole file (RFC 9110 lets a server ignore Range), never a 416.
    const ranged = await get(files.installer, { method: 'HEAD', headers: { Range: 'bytes=0-9' } });
    assert.equal(ranged.status, 200);
    assert.equal(ranged.headers.get('accept-ranges'), 'none');
    assert.equal(ranged.headers.get('content-length'), String(files.split[0].size));
    assert.equal((await get(files.installer, { method: 'HEAD' })).headers.get('content-length'), String(files.split[0].size));
  });
});

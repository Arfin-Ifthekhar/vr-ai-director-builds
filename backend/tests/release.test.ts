import { describe, it } from 'node:test';
import assert from 'node:assert/strict';
import { appRelease, parseRelease } from '../src/release';
import { renderSite, releaseFiles } from '../src/site';

describe('checked-in release metadata validation', () => {
  it('pins the published installer to this Worker download route', () => {
    if (!appRelease.downloadUrl) return;
    const url = new URL(appRelease.downloadUrl);
    assert.equal(url.origin, 'https://download.vr-ai-director.workers.dev');
    assert.equal(url.pathname, `/downloads/${releaseFiles[0]}`);
    assert.equal(url.search, '');
  });

  it('accepts a paired public HTTPS installer and normalizes its checksum', () => {
    const value = parseRelease({ version: '0.1.2', downloadUrl: 'https://downloads.example.com/app.exe', sha256: 'A'.repeat(64) });
    assert.deepEqual(value, { version: '0.1.2', downloadUrl: 'https://downloads.example.com/app.exe', sha256: 'a'.repeat(64) });
  });

  it('rejects malformed versions, incomplete artifacts and unsafe links', () => {
    for (const value of [
      { version: 'v0.1.2', downloadUrl: null, sha256: null },
      { version: '0.01.2', downloadUrl: null, sha256: null },
      { version: '2147483648.1.2', downloadUrl: null, sha256: null },
      { version: '0.1.2', downloadUrl: 'https://downloads.example.com/app.exe', sha256: null },
      { version: '0.1.2', downloadUrl: 'https://localhost/app.exe', sha256: 'a'.repeat(64) },
      { version: '0.1.2', downloadUrl: 'https://downloads.example.com/app.exe#fragment', sha256: 'a'.repeat(64) },
      { version: '0.1.2', downloadUrl: null, sha256: null, internal: 'secret' },
    ]) assert.throws(() => parseRelease(value));
  });

  it('shows hosted downloads only when release metadata contains the installer link', () => {
    const pending = renderSite({version:'0.1.1',downloadUrl:null,sha256:null});
    assert.match(pending, /Download publishing soon/);
    assert.equal(pending.includes('href="/downloads/VR-AI-Detector-win-x64.zip"'), false);
    const hosted = renderSite({version:'0.1.1',downloadUrl:'https://catalog.example.test/downloads/VR-AI-Detector-Setup-0.1.1.exe',sha256:'a'.repeat(64)});
    assert.match(hosted, /href="https:\/\/catalog\.example\.test\/downloads\/VR-AI-Detector-Setup-0\.1\.1\.exe"/);
    for (const name of releaseFiles.slice(1))
      assert.ok(hosted.includes(`href="/downloads/${name}"`));
    // Players see one installer; the developer files are one kit, and the Game Builder isn't listed on its own.
    assert.equal((hosted.match(/href="\/downloads\//g) ?? []).length, releaseFiles.length);
    assert.match(hosted, /Developer &amp; source kit|Developer & source kit/);
    assert.match(hosted, /setup works offline/);
  });
});

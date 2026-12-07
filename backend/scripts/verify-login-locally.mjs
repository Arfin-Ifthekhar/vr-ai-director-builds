// Checks a pending login (.private/secret-upload.json) against a local copy of the Worker
// (Miniflare, nothing leaves this computer) before it is uploaded to Cloudflare.
// Usage: VRAID_DEV_PASSWORD=... node --import tsx scripts/verify-login-locally.mjs <username>
import { readFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { Miniflare, convertV4MiniflareOptions } from 'miniflare';

const backend = resolve(import.meta.dirname, '..');
const username = process.argv[2];
const password = process.env.VRAID_DEV_PASSWORD;
if (!username || !password) { console.error('Usage: VRAID_DEV_PASSWORD=... node --import tsx scripts/verify-login-locally.mjs <username>'); process.exit(2); }
const secrets = JSON.parse(await readFile(resolve(backend, '../.private/secret-upload.json'), 'utf8'));
const mf = new Miniflare(convertV4MiniflareOptions({
  scriptPath: resolve(backend, 'dist/index.js'), modules: true, compatibilityDate: '2026-11-01',
  d1Databases: { DB: 'verify-login' }, bindings: secrets,
}));
try {
  const db = await mf.getD1Database('DB');
  for (const statement of (await readFile(resolve(backend, 'migrations/0001_catalog.sql'), 'utf8')).split(';').map(s => s.trim()).filter(Boolean))
    await db.prepare(statement).run();
  const login = (u, p, ip) => mf.dispatchFetch('https://local.test/v1/creator/login', {
    method: 'POST', headers: { 'Content-Type': 'application/json', 'CF-Connecting-IP': ip }, body: JSON.stringify({ username: u, password: p }),
  });
  const results = {
    correct: (await login(username, password, '198.51.100.1')).status,
    capitalised: (await login(username.toUpperCase(), password, '198.51.100.2')).status,
    wrongPassword: (await login(username, password + 'x', '198.51.100.3')).status,
    wrongUsername: (await login('creator', password, '198.51.100.4')).status,
  };
  console.log(results);
  const ok = results.correct === 200 && results.capitalised === 200 && results.wrongPassword === 401 && results.wrongUsername === 401;
  console.log(ok ? 'Local login check passed.' : 'Local login check FAILED.');
  process.exitCode = ok ? 0 : 1;
} finally { await mf.dispose(); }

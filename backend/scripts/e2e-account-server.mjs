// Runs the real Worker locally (Miniflare, local D1) with Google's token endpoint simulated, for the desktop app's
// end-to-end account test. Usage: node scripts/e2e-account-server.mjs [port]. Stops when stdin closes.
//
// The simulated Google accepts codes of the form "e2e.<account>.<PKCE challenge>" and checks that the verifier the
// Worker forwards hashes to that challenge, so PKCE is verified across the app, the Worker and "Google".
import { createHash } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { Miniflare, convertV4MiniflareOptions } from 'miniflare';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const clientId = '123456789012-e2etestclientid.apps.googleusercontent.com';
const port = Number(process.argv[2] ?? 8799);
const b64 = value => Buffer.from(JSON.stringify(value)).toString('base64url');

const mf = new Miniflare(convertV4MiniflareOptions({
  scriptPath: resolve(root, 'dist/index.js'), modules: true, compatibilityDate: '2026-11-01',
  d1Databases: { DB: 'e2e-account' }, host: '127.0.0.1', port,
  bindings: { GOOGLE_CLIENT_ID: clientId, GOOGLE_CLIENT_SECRET: 'GOCSPX-e2e-secret' },
  outboundService: async request => {
    if (request.url !== 'https://oauth2.googleapis.com/token') return new Response('Not simulated', { status: 502 });
    const form = new URLSearchParams(await request.text());
    const [prefix, account, challenge] = (form.get('code') ?? '').split('.');
    const verified = createHash('sha256').update(form.get('code_verifier') ?? '').digest('base64url') === challenge;
    if (prefix !== 'e2e' || !account || !verified || form.get('client_secret') !== 'GOCSPX-e2e-secret')
      return Response.json({ error: 'invalid_grant' }, { status: 400 });
    const now = Math.floor(Date.now() / 1000);
    const claims = { iss: 'https://accounts.google.com', aud: clientId, azp: clientId, sub: account, email: `${account}@example.com`, email_verified: true, name: `Player ${account}`, iat: now, exp: now + 3600 };
    return Response.json({ id_token: `${b64({ alg: 'RS256' })}.${b64(claims)}.sig`, access_token: 'unused', expires_in: 3600 });
  },
}));
const db = await mf.getD1Database('DB');
for (const file of ['0001_catalog.sql', '0002_builds.sql', '0003_accounts.sql'])
  for (const statement of (await readFile(resolve(root, 'migrations', file), 'utf8')).split(';').map(s => s.trim()).filter(Boolean)) await db.prepare(statement).run();
const url = await mf.ready;
console.log(`E2E_SERVER ${url.href}`);
process.stdin.resume();
process.stdin.on('end', async () => { await mf.dispose(); process.exit(0); });
process.on('SIGTERM', async () => { await mf.dispose(); process.exit(0); });

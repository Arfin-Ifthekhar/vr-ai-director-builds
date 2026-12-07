// Sets your own developer username and password for the catalog service.
// Run it yourself in a terminal: the password is typed here, hashed on this computer,
// and only the hash is sent to Cloudflare. Nothing is printed or written in plain text.
//
//   cd backend && npm run set-developer-login
//
import { spawnSync } from 'node:child_process';
import { chmod, mkdir, readFile, rename, unlink, writeFile } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import { randomBytes } from 'node:crypto';
import { resolve } from 'node:path';
import { createInterface } from 'node:readline';
import { hashDeveloperPassword, normalizeUsername, passwordProblem, usernameProblem } from './developer-password.mjs';

const backend = resolve(import.meta.dirname, '..');
const privateDir = resolve(backend, '../.private');
const secretsFile = resolve(privateDir, 'cloudflare-secrets.json');
const wrangler = resolve(backend, 'node_modules/.bin/wrangler');

function fail(message) { console.error('\n✗ ' + message); process.exit(1); }
async function removeIfPresent(path) { try { await unlink(path); } catch (error) { if (error.code !== 'ENOENT') throw error; } }
function run(args, label) {
  console.log(`\n→ ${label}`);
  const result = spawnSync(wrangler, args, { cwd: backend, stdio: 'inherit' });
  if (result.status !== 0) fail(`${label} failed. Fix the problem shown above and run this script again.`);
}
// Reads one line. Hidden input switches the terminal to raw mode and echoes nothing at all, so typed
// or pasted secrets never appear on screen or in the terminal's scrollback.
function ask(question, hidden = false) {
  if (!hidden) {
    return new Promise(done => {
      const rl = createInterface({ input: process.stdin, output: process.stdout, terminal: true });
      rl.question(question, answer => { rl.close(); done(answer.trim()); });
    });
  }
  return new Promise(done => {
    process.stdout.write(question);
    const stdin = process.stdin;
    let value = '';
    stdin.setRawMode(true);
    stdin.resume();
    stdin.setEncoding('utf8');
    const onData = chunk => {
      for (const ch of chunk) {
        if (ch === '\r' || ch === '\n') {
          stdin.setRawMode(false); stdin.pause(); stdin.removeListener('data', onData);
          process.stdout.write('\n');
          done(value.trim());
          return;
        }
        if (ch === '\u0003') { stdin.setRawMode(false); process.stdout.write('\n'); process.exit(130); }
        if (ch === '\u007f' || ch === '\b') value = value.slice(0, -1);
        else if (ch >= ' ') value += ch;
      }
    };
    stdin.on('data', onData);
  });
}

const [major, minor] = process.versions.node.split('.').map(Number);
if (major < 22 || (major === 22 && minor < 12)) fail(`Node.js 22.12 or newer is required (this is ${process.versions.node}). Run: nvm use 22`);
if (!process.stdin.isTTY) fail('Run this in an interactive terminal so the password can be typed privately.');
if (!existsSync(wrangler)) fail('Wrangler is not installed. Run: npm ci');

console.log('VR AI Director · set your developer login');
run(['whoami'], 'Checking your Cloudflare sign-in');

let username;
for (;;) {
  username = normalizeUsername(await ask('\nDeveloper username: '));
  const problem = usernameProblem(username);
  if (!problem) break;
  console.log('  ' + problem);
}
let password;
for (;;) {
  password = await ask('New password (hidden, at least 12 characters): ', true);
  const problem = passwordProblem(password, username);
  if (problem) { console.log('  ' + problem); continue; }
  if (await ask('Repeat password (hidden): ', true) === password) break;
  console.log('  The passwords did not match. Try again.');
}

await mkdir(privateDir, { recursive: true, mode: 0o700 });
await chmod(privateDir, 0o700);
const existing = existsSync(secretsFile) ? JSON.parse(await readFile(secretsFile, 'utf8')) : {};
const pepper = typeof existing.AUTH_PEPPER === 'string' && existing.AUTH_PEPPER.length >= 43 ? existing.AUTH_PEPPER : randomBytes(32).toString('base64url');
const secrets = { CREATOR_USERNAME: username, CREATOR_PASSWORD_HASH: hashDeveloperPassword(password, pepper), AUTH_PEPPER: pepper };
password = '';

// 1. Deploy the Worker that understands chosen passwords. Until step 2 the old login still works.
run(['deploy'], 'Deploying the catalog service');
// 2. Replace the login secrets. Only the username and the password hash leave this computer.
const upload = resolve(privateDir, `secret-upload-${process.pid}.json`);
await writeFile(upload, JSON.stringify(secrets), { mode: 0o600 });
try { run(['secret', 'bulk', upload], 'Saving your login on Cloudflare'); }
finally { await removeIfPresent(upload); }
// 3. Sign out every existing developer session.
run(['d1', 'execute', 'vr-ai-detector-catalog', '--remote', '--command', 'DELETE FROM creator_sessions'], 'Signing out existing developer sessions');

await writeFile(secretsFile + '.tmp', JSON.stringify(secrets), { mode: 0o600 });
await rename(secretsFile + '.tmp', secretsFile);
await removeIfPresent(resolve(privateDir, 'creator-credentials.txt'));
console.log(`\n✓ Done. In VR AI Director open Settings → Developer access → Log in, and use "${username}" with your new password.`);
console.log('  The old generated password no longer works, and its file was deleted.');

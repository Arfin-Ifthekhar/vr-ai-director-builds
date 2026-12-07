// Connects the automatic game build service. Run it yourself in a terminal (Node 22.12+):
//
//   cd backend && npm run setup-build-service -- <owner/builds-repo>
//
// It asks for your Unity login and a GitHub token with hidden input, then stores them as encrypted
// secrets: Unity login and licence + a fresh builder token in the GitHub repository (for the build
// workflow), and the GitHub token + the builder token's SHA-256 in the Cloudflare Worker. No secret is
// printed, written to disk, or sent anywhere else.
import { spawnSync } from 'node:child_process';
import { createHash, randomBytes } from 'node:crypto';
import { existsSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { createInterface } from 'node:readline';

const backend = resolve(import.meta.dirname, '..');
const wrangler = resolve(backend, 'node_modules/.bin/wrangler');
const site = 'https://download.vr-ai-director.workers.dev';
const repo = process.argv[2] || '';

function fail(message) { console.error('\n✗ ' + message); process.exit(1); }
function run(command, args, label, input) {
  console.log(`→ ${label}`);
  const result = spawnSync(command, args, { cwd: backend, input, stdio: [input === undefined ? 'inherit' : 'pipe', 'inherit', 'inherit'] });
  if (result.status !== 0) fail(`${label} failed. Fix the problem above and run this script again.`);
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
if (!process.stdin.isTTY) fail('Run this in an interactive terminal so secrets can be typed privately.');
if (!/^[A-Za-z0-9-]{1,39}\/[A-Za-z0-9._-]{1,100}$/.test(repo)) fail('Usage: npm run setup-build-service -- <owner/builds-repo>');
if (!existsSync(wrangler)) fail('Wrangler is not installed. Run: npm ci');
run('gh', ['repo', 'view', repo, '--json', 'name'], `Checking GitHub repository ${repo}`);

console.log('\nUnity (used only inside the GitHub build workflow to run Unity in batch mode).');
console.log('Tip: use a Unity account dedicated to builds, because the games you build run code inside that workflow.');
const unityEmail = await ask('Unity account email: ');
const unityPassword = await ask('Unity account password (hidden): ', true);
const licenseDefault = process.platform === 'win32' ? 'C:\\ProgramData\\Unity\\Unity_lic.ulf' : '/Library/Application Support/Unity/Unity_lic.ulf';
const licensePath = (await ask(`Unity licence file [${licenseDefault}]: `)) || licenseDefault;
if (!existsSync(licensePath)) fail('Licence file not found. In Unity Hub: Preferences → Licenses → Add → Get a free personal licence, then run this again.');
const license = readFileSync(licensePath, 'utf8');
if (!license.includes('<License') || license.length > 64 * 1024) fail('That file does not look like a Unity licence (.ulf).');

console.log('\nGitHub token for the catalog service: a fine-grained token with access to only');
console.log(`${repo} and the permission "Actions: Read and write" (GitHub → Settings → Developer settings → Fine-grained tokens).`);
const dispatchToken = await ask('GitHub token (hidden): ', true);
if (!/^(github_pat_|ghp_)[A-Za-z0-9_]{20,}$/.test(dispatchToken)) fail('That does not look like a GitHub token.');

const builderToken = randomBytes(32).toString('base64url');
const builderHash = createHash('sha256').update(builderToken).digest('hex');

run('gh', ['secret', 'set', 'UNITY_EMAIL', '--repo', repo], 'Saving Unity email in GitHub', unityEmail);
run('gh', ['secret', 'set', 'UNITY_PASSWORD', '--repo', repo], 'Saving Unity password in GitHub', unityPassword);
run('gh', ['secret', 'set', 'UNITY_LICENSE', '--repo', repo], 'Saving Unity licence in GitHub', license);
run('gh', ['secret', 'set', 'VRAID_BUILDER_TOKEN', '--repo', repo], 'Saving builder token in GitHub', builderToken);
run('gh', ['variable', 'set', 'VRAID_SITE', '--repo', repo, '--body', site], 'Saving catalog address in GitHub');
run(wrangler, ['secret', 'put', 'GITHUB_DISPATCH_TOKEN'], 'Saving GitHub token in Cloudflare', dispatchToken);
run(wrangler, ['secret', 'put', 'BUILDER_TOKEN_HASH'], 'Saving builder token hash in Cloudflare', builderHash);
console.log('\n✓ Build service connected. In VR AI Director: Settings → Developer access → Build a game from GitHub.');

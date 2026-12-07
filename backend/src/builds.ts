// Automatic game builds: a signed-in developer asks for an open-source Unity VR game on GitHub to be
// built; the Worker records the build and starts the GitHub Actions workflow in the builds repository,
// which reports progress and finally publishes the game as Unverified with a separate builder token.
import { parseManifest, type GameManifest } from './manifest';

export interface BuildEnv {
  DB: D1Database;
  BUILDS_REPO?: string;            // owner/name of the repository that holds the build workflow and releases
  GITHUB_DISPATCH_TOKEN?: string;  // fine-grained GitHub token: Actions read/write on BUILDS_REPO only
  BUILDER_TOKEN_HASH?: string;     // SHA-256 (hex) of the token the workflow uses to report back
}

export class BuildError extends Error { constructor(public status: number, message: string) { super(message); } }

const REPOSITORY = /^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})\/[A-Za-z0-9._-]{1,100}$/;
const GIT_REF = /^[A-Za-z0-9][A-Za-z0-9._/-]{0,99}$/;
const GAME_ID = /^[a-z0-9][a-z0-9-]{0,79}$/;
const BUILD_ID = /^[A-Za-z0-9_-]{16,64}$/;
const STATUSES = ['queued', 'preparing', 'building', 'publishing', 'published', 'failed', 'cancelled'] as const;
const FINAL = new Set(['published', 'failed', 'cancelled']);
const MAX_ACTIVE = 3, MAX_PER_DAY = 20;

export type BuildRow = { id: string; repository: string; ref: string; game_id: string; title: string; status: string; message: string; run_url: string; created_at: number; updated_at: number };

function configured(env: BuildEnv): asserts env is Required<BuildEnv> {
  if (!env.BUILDS_REPO || !REPOSITORY.test(env.BUILDS_REPO) || !env.GITHUB_DISPATCH_TOKEN || !/^[a-f0-9]{64}$/i.test(env.BUILDER_TOKEN_HASH || ''))
    throw new BuildError(503, 'Automatic builds are not set up on this catalog service yet.');
}

/** Accepts "owner/name" or a github.com URL (with optional .git or /tree/<ref>). */
export function parseRepository(value: unknown): { repository: string; ref: string } {
  if (typeof value !== 'string' || value.length > 300) throw new BuildError(400, 'Enter a GitHub repository such as owner/name.');
  let text = value.trim().replace(/\.git$/i, '').replace(/\/+$/, '');
  let ref = '';
  const url = /^https:\/\/github\.com\/([^/?#]+\/[^/?#]+)(?:\/tree\/([^?#]+))?(?:[?#].*)?$/i.exec(text);
  if (url) { text = url[1].replace(/\.git$/i, ''); ref = url[2] ? decodeURIComponent(url[2]) : ''; }
  if (!REPOSITORY.test(text)) throw new BuildError(400, 'Enter a public GitHub repository as owner/name or its github.com link.');
  if (ref && !GIT_REF.test(ref)) throw new BuildError(400, 'That branch or tag name is not valid.');
  return { repository: text, ref };
}

/** "oculus-samples/Unity-FirstHand" → id "firsthand", title "First Hand". */
export function deriveGame(repository: string, title?: unknown): { gameId: string; title: string } {
  const name = repository.split('/')[1].replace(/^unity[-_ ]?/i, '') || repository.split('/')[1];
  let gameId = name.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '').slice(0, 80) || 'game';
  if (!/^[a-z0-9]/.test(gameId)) gameId = 'game-' + gameId;
  const derived = name.replace(/[-_.]+/g, ' ').replace(/([a-z0-9])([A-Z])/g, '$1 $2').replace(/\s+/g, ' ').trim();
  const titled = /[A-Z]/.test(derived) ? derived : derived.split(' ').filter(Boolean).map(w => w[0].toUpperCase() + w.slice(1)).join(' ');
  const chosen = typeof title === 'string' && title.trim() ? title.trim() : titled;
  if (chosen.length > 120 || /[\u0000-\u001f<>]/.test(chosen)) throw new BuildError(400, 'Title must be 1–120 characters without < or >.');
  return { gameId: gameId.slice(0, 80), title: chosen || gameId };
}

const toBuild = (r: BuildRow) => ({ id: r.id, repository: r.repository, ref: r.ref, gameId: r.game_id, title: r.title, status: r.status,
  message: r.message, runUrl: r.run_url, createdAt: new Date(r.created_at * 1000).toISOString(), updatedAt: new Date(r.updated_at * 1000).toISOString() });

export async function startBuild(env: BuildEnv, body: Record<string, unknown>, now: number) {
  configured(env);
  const { repository, ref: urlRef } = parseRepository(body.repository);
  const ref = typeof body.ref === 'string' && body.ref.trim() ? body.ref.trim() : urlRef;
  if (ref && !GIT_REF.test(ref)) throw new BuildError(400, 'That branch or tag name is not valid.');
  const { gameId, title } = deriveGame(repository, body.title);
  const counts = await env.DB.prepare(`SELECT
      SUM(CASE WHEN status NOT IN ('published','failed','cancelled') AND created_at > ? THEN 1 ELSE 0 END) AS active,
      SUM(CASE WHEN created_at > ? THEN 1 ELSE 0 END) AS today FROM builds`).bind(now - 8 * 3600, now - 86400).first<{ active: number | null; today: number | null }>();
  if ((counts?.active ?? 0) >= MAX_ACTIVE) throw new BuildError(429, `Up to ${MAX_ACTIVE} builds can run at once. Wait for one to finish.`);
  if ((counts?.today ?? 0) >= MAX_PER_DAY) throw new BuildError(429, `The daily limit of ${MAX_PER_DAY} builds was reached. Try again tomorrow.`);
  const id = btoa(String.fromCharCode(...crypto.getRandomValues(new Uint8Array(16)))).replaceAll('+', '-').replaceAll('/', '_').replaceAll('=', '');
  await env.DB.prepare('INSERT INTO builds(id,repository,ref,game_id,title,status,message,created_at,updated_at) VALUES(?,?,?,?,?,?,?,?,?)')
    .bind(id, repository, ref, gameId, title, 'queued', 'Waiting for the build server.', now, now).run();
  let response: Response;
  try {
    response = await fetch(`https://api.github.com/repos/${env.BUILDS_REPO}/actions/workflows/build-game.yml/dispatches`, {
      method: 'POST',
      headers: { Authorization: `Bearer ${env.GITHUB_DISPATCH_TOKEN}`, Accept: 'application/vnd.github+json', 'User-Agent': 'vr-ai-director-catalog', 'Content-Type': 'application/json', 'X-GitHub-Api-Version': '2022-11-28' },
      body: JSON.stringify({ inputs: { build_id: id, repository, ref, game_id: gameId, title }, ref: 'main' }),
    });
  } catch {
    // A network error must not leave the build "queued" for 8 hours, holding one of the few build slots.
    await setStatus(env, id, 'failed', 'The build server could not be reached.', '', now);
    throw new BuildError(502, 'The build server could not be reached. Try again in a few minutes.');
  }
  if (response.status !== 204) {
    await setStatus(env, id, 'failed', `The build server could not be started (GitHub ${response.status}).`, '', now);
    throw new BuildError(502, `The build server could not be started (GitHub ${response.status}). Check the build service setup.`);
  }
  const row = await env.DB.prepare('SELECT * FROM builds WHERE id=?').bind(id).first<BuildRow>();
  return toBuild(row!);
}

export async function listBuilds(env: BuildEnv) {
  const rows = await env.DB.prepare('SELECT * FROM builds ORDER BY created_at DESC LIMIT 20').all<BuildRow>();
  return { builds: rows.results.map(toBuild) };
}

async function setStatus(env: BuildEnv, id: string, status: string, message: string, runUrl: string, now: number) {
  // The first final status wins, so a specific failure reason is not replaced by a later generic one.
  return env.DB.prepare(`UPDATE builds SET status=?, message=?, run_url=CASE WHEN ?<>'' THEN ? ELSE run_url END, updated_at=?
    WHERE id=? AND status NOT IN ('published','failed','cancelled')`).bind(status, message, runUrl, runUrl, now, id).run();
}

async function digest(value: string) {
  return [...new Uint8Array(await crypto.subtle.digest('SHA-256', new TextEncoder().encode(value)))].map(x => x.toString(16).padStart(2, '0')).join('');
}

export async function requireBuilder(env: BuildEnv, request: Request) {
  configured(env);
  const header = request.headers.get('Authorization') || '';
  if (!/^Bearer [A-Za-z0-9_-]{43}$/.test(header)) throw new BuildError(401, 'Builder authentication required.');
  const candidate = await digest(header.slice(7)), expected = env.BUILDER_TOKEN_HASH.toLowerCase();
  let difference = candidate.length ^ expected.length;
  for (let i = 0; i < 64; i++) difference |= (candidate.charCodeAt(i) || 0) ^ (expected.charCodeAt(i) || 0);
  if (difference !== 0) throw new BuildError(401, 'Builder authentication required.');
}

export async function reportStatus(env: BuildEnv, id: string, body: Record<string, unknown>, now: number) {
  if (!BUILD_ID.test(id)) throw new BuildError(404, 'Build not found.');
  const status = body.status, message = typeof body.message === 'string' ? body.message.slice(0, 500) : '';
  if (typeof status !== 'string' || !(STATUSES as readonly string[]).includes(status) || status === 'published')
    throw new BuildError(400, 'Unknown build status.');
  const runUrl = typeof body.runUrl === 'string' && body.runUrl.startsWith(`https://github.com/${env.BUILDS_REPO}/actions/runs/`) && body.runUrl.length < 300 ? body.runUrl : '';
  const result = await setStatus(env, id, status, message, runUrl, now);
  if (result.meta.changes === 0) {
    const exists = await env.DB.prepare('SELECT status FROM builds WHERE id=?').bind(id).first<{ status: string }>();
    if (!exists) throw new BuildError(404, 'Build not found.');
  }
}

export async function publishBuild(env: BuildEnv, body: Record<string, unknown>, now: number) {
  const id = body.buildId;
  if (typeof id !== 'string' || !BUILD_ID.test(id)) throw new BuildError(400, 'Build id required.');
  const build = await env.DB.prepare('SELECT * FROM builds WHERE id=?').bind(id).first<BuildRow>();
  if (!build) throw new BuildError(404, 'Build not found.');
  if (FINAL.has(build.status)) throw new BuildError(409, 'This build has already finished.');
  let manifest: GameManifest;
  try { manifest = parseManifest(body.manifest); } catch (error) { throw new BuildError(400, (error as Error).message); }
  // GitHub owner and repository names are case-insensitive; the secret may be spelled differently from the URL.
  const releasePrefix = `https://github.com/${env.BUILDS_REPO}/releases/download/`.toLowerCase();
  if (manifest.id !== build.game_id || manifest.adapterId !== build.game_id || manifest.integration !== 'built-in' ||
      manifest.compatibility !== 'unverified' || manifest.integrationPackages.length !== 0 || !manifest.gameArchive.url.toLowerCase().startsWith(releasePrefix))
    throw new BuildError(400, 'The build service sent a manifest that does not match this build.');
  const existing = await env.DB.prepare('SELECT manifest FROM games WHERE id=?').bind(manifest.id).first<{ manifest: string }>();
  if (existing && (JSON.parse(existing.manifest) as Partial<GameManifest>).integration !== 'built-in')
    throw new BuildError(409, `A game with id "${manifest.id}" was published by hand and is not replaced by automatic builds.`);
  // A new automatic build of the same game replaces the previous one and needs testing again.
  const result = await env.DB.prepare(`INSERT INTO games(id,manifest,created_at) SELECT ?,?,? WHERE (SELECT COUNT(*) FROM games)<1000 OR EXISTS(SELECT 1 FROM games WHERE id=?)
    ON CONFLICT(id) DO UPDATE SET manifest=excluded.manifest`).bind(manifest.id, JSON.stringify(manifest), now, manifest.id).run();
  if (result.meta.changes === 0) throw new BuildError(409, 'The game library is full (1,000 games).');
  await env.DB.prepare(`UPDATE builds SET status='published', message=?, updated_at=? WHERE id=?`)
    .bind(`${manifest.title} ${manifest.version} is in the game library as Unverified.`, now, id).run();
  return { id: manifest.id, version: manifest.version };
}

export async function setCompatibility(env: BuildEnv, gameId: string, body: Record<string, unknown>) {
  if (!GAME_ID.test(gameId)) throw new BuildError(404, 'Game not found.');
  const compatibility = body.compatibility;
  if (compatibility !== 'supported' && compatibility !== 'unverified' && compatibility !== 'unsupported')
    throw new BuildError(400, 'Choose supported, unverified or unsupported.');
  const row = await env.DB.prepare('SELECT manifest FROM games WHERE id=?').bind(gameId).first<{ manifest: string }>();
  if (!row) throw new BuildError(404, 'Game not found.');
  const notes = typeof body.notes === 'string' ? body.notes.trim().slice(0, 2000) : undefined;
  let manifest: GameManifest;
  try { manifest = parseManifest({ ...JSON.parse(row.manifest), compatibility, ...(notes !== undefined ? { compatibilityNotes: notes } : {}) }); }
  catch (error) { throw new BuildError(400, 'This game cannot be marked ' + compatibility + ': ' + (error as Error).message); }
  await env.DB.prepare('UPDATE games SET manifest=? WHERE id=?').bind(JSON.stringify(manifest), gameId).run();
  return { id: gameId, compatibility };
}

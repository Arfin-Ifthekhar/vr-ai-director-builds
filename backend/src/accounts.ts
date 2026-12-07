// Player accounts: "Sign in with Google" for the desktop app, and the player's session history saved to that account.
//
// The app runs Google's sign-in in the player's browser (OAuth 2.0 for installed apps: loopback redirect on 127.0.0.1
// and PKCE). It hands the one-time code and its PKCE verifier to this Worker, which exchanges them with Google using the
// client secret kept here as a Worker secret. The ID token comes straight back from Google's token endpoint over TLS,
// so its signature does not need checking (OpenID Connect Core 3.1.3.7); its audience, issuer and expiry still are.
// Only the Google account ID, email and name are stored. Google tokens are not kept.

export interface AccountEnv {
  DB: D1Database;
  GOOGLE_CLIENT_ID?: string;
  GOOGLE_CLIENT_SECRET?: string;
}

export class AccountError extends Error { constructor(public status: number, message: string) { super(message); } }

type ReadBody = (request: Request) => Promise<unknown>;

const enc = new TextEncoder();
const SESSION_SECONDS = 90 * 24 * 60 * 60;
const MAX_HISTORY = 1000;
const MAX_UPLOAD = 50;
const GOOGLE_TOKEN_URL = 'https://oauth2.googleapis.com/token';
const GOOGLE_ISSUERS = new Set(['accounts.google.com', 'https://accounts.google.com']);
const ID = /^[A-Za-z0-9_-]{1,64}$/;
const LOOPBACK_REDIRECT = /^http:\/\/127\.0\.0\.1:(\d{1,5})\/$/;

function hex(buffer: ArrayBuffer): string { return [...new Uint8Array(buffer)].map(x => x.toString(16).padStart(2, '0')).join(''); }
async function digest(value: string): Promise<string> { return hex(await crypto.subtle.digest('SHA-256', enc.encode(value))); }
function randomToken(): string {
  return btoa(String.fromCharCode(...crypto.getRandomValues(new Uint8Array(32)))).replaceAll('+', '-').replaceAll('/', '_').replaceAll('=', '');
}
function json(data: unknown, status = 200): Response {
  return new Response(JSON.stringify(data), { status, headers: { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff', 'Referrer-Policy': 'no-referrer' } });
}
const noContent = () => new Response(null, { status: 204, headers: { 'Cache-Control': 'no-store' } });

export function googleConfigured(env: AccountEnv): boolean {
  return /^[0-9]+-[a-z0-9]+\.apps\.googleusercontent\.com$/.test(env.GOOGLE_CLIENT_ID ?? '') && (env.GOOGLE_CLIENT_SECRET?.length ?? 0) >= 10;
}

function decodeIdToken(idToken: string): Record<string, unknown> {
  const parts = idToken.split('.');
  if (parts.length !== 3) throw new AccountError(502, 'Google returned an unexpected sign-in response.');
  try {
    const padded = parts[1].replaceAll('-', '+').replaceAll('_', '/') + '='.repeat((4 - parts[1].length % 4) % 4);
    const bytes = Uint8Array.from(atob(padded), c => c.charCodeAt(0));
    const payload = JSON.parse(new TextDecoder('utf-8', { fatal: true, ignoreBOM: true }).decode(bytes));
    if (!payload || typeof payload !== 'object') throw new Error();
    return payload as Record<string, unknown>;
  } catch { throw new AccountError(502, 'Google returned an unexpected sign-in response.'); }
}

/** Sign-in attempts per IP address, 20 every 15 minutes. */
async function limitSignIn(request: Request, env: AccountEnv, now: number): Promise<void> {
  const ip = request.headers.get('CF-Connecting-IP') || 'local';
  const window = Math.floor(now / 900);
  const row = await env.DB.prepare('INSERT INTO auth_attempts(bucket,count,expires_at) VALUES(?,1,?) ON CONFLICT(bucket) DO UPDATE SET count=count+1 RETURNING count')
    .bind(await digest(`google-sign-in\0${ip}\0${window}`), (window + 1) * 900).first<{ count: number }>();
  if (!row || row.count > 20) throw new AccountError(429, 'Too many sign-in attempts. Try again in 15 minutes.');
}

async function signInWithGoogle(request: Request, env: AccountEnv, now: number, readBody: ReadBody): Promise<Response> {
  if (!googleConfigured(env)) throw new AccountError(503, 'Google sign-in has not been set up on this server yet.');
  await limitSignIn(request, env, now);
  const value = await readBody(request) as Record<string, unknown>;
  const code = value?.code, verifier = value?.codeVerifier, redirect = value?.redirectUri;
  if (typeof code !== 'string' || code.length < 10 || code.length > 2048) throw new AccountError(400, 'The Google sign-in code is missing.');
  if (typeof verifier !== 'string' || !/^[A-Za-z0-9._~-]{43,128}$/.test(verifier)) throw new AccountError(400, 'The sign-in verifier is invalid.');
  const port = typeof redirect === 'string' ? LOOPBACK_REDIRECT.exec(redirect) : null;
  if (!port || Number(port[1]) < 1024 || Number(port[1]) > 65535) throw new AccountError(400, 'The sign-in return address must be this PC (127.0.0.1).');

  const response = await fetch(GOOGLE_TOKEN_URL, {
    method: 'POST',
    headers: { 'Content-Type': 'application/x-www-form-urlencoded', Accept: 'application/json' },
    body: new URLSearchParams({ code, code_verifier: verifier, redirect_uri: redirect as string, client_id: env.GOOGLE_CLIENT_ID!, client_secret: env.GOOGLE_CLIENT_SECRET!, grant_type: 'authorization_code' }),
  });
  const token = await response.json().catch(() => null) as { id_token?: unknown } | null;
  if (!response.ok) {
    if (response.status === 400) throw new AccountError(401, 'Google did not accept this sign-in. It may have expired. Try again.');
    throw new AccountError(502, 'Google sign-in is unavailable right now. Try again later.');
  }
  if (typeof token?.id_token !== 'string') throw new AccountError(502, 'Google returned an unexpected sign-in response.');
  const claims = decodeIdToken(token.id_token);
  const audience = Array.isArray(claims.aud) ? claims.aud : [claims.aud];
  if (!audience.includes(env.GOOGLE_CLIENT_ID) || (Array.isArray(claims.aud) && claims.azp !== env.GOOGLE_CLIENT_ID))
    throw new AccountError(401, 'This Google sign-in was made for a different app.');
  if (!GOOGLE_ISSUERS.has(String(claims.iss))) throw new AccountError(401, 'This sign-in did not come from Google.');
  if (typeof claims.exp !== 'number' || claims.exp <= now) throw new AccountError(401, 'This Google sign-in has expired. Try again.');
  if (typeof claims.sub !== 'string' || !/^[0-9A-Za-z_-]{1,255}$/.test(claims.sub)) throw new AccountError(502, 'Google returned an unexpected sign-in response.');
  const email = claims.email_verified === true && typeof claims.email === 'string' ? claims.email.slice(0, 320) : '';
  const name = typeof claims.name === 'string' ? claims.name.slice(0, 120) : '';

  const user = await env.DB.prepare(
    'INSERT INTO users(id,google_sub,email,name,created_at,last_seen_at) VALUES(?,?,?,?,?,?) ' +
    'ON CONFLICT(google_sub) DO UPDATE SET email=excluded.email,name=excluded.name,last_seen_at=excluded.last_seen_at RETURNING id,email,name')
    .bind(randomToken(), claims.sub, email, name, now, now).first<{ id: string; email: string; name: string }>();
  if (!user) throw new AccountError(503, 'Account service is temporarily unavailable.');
  const session = randomToken();
  const expires = now + SESSION_SECONDS;
  await env.DB.prepare('INSERT INTO user_sessions(token_hash,user_id,expires_at) VALUES(?,?,?)').bind(await digest(session), user.id, expires).run();
  return json({ token: session, expiresAt: new Date(expires * 1000).toISOString(), user: { name: user.name, email: user.email } });
}

async function signedIn(request: Request, env: AccountEnv, now: number): Promise<{ userId: string; tokenHash: string }> {
  const authorization = request.headers.get('Authorization') || '';
  if (!/^Bearer [A-Za-z0-9_-]{43}$/.test(authorization)) throw new AccountError(401, 'Sign in with Google first.');
  const tokenHash = await digest(authorization.slice(7));
  const row = await env.DB.prepare('SELECT user_id,expires_at FROM user_sessions WHERE token_hash=?').bind(tokenHash).first<{ user_id: string; expires_at: number }>();
  if (!row || row.expires_at <= now) throw new AccountError(401, 'Your sign-in has expired. Sign in with Google again.');
  return { userId: row.user_id, tokenHash };
}

type HistoryRow = { id: string; game_title: string; started_at: string; ended_at: string | null; status: string; error: string | null; device: string };
const toSession = (r: HistoryRow) => ({ id: r.id, gameTitle: r.game_title, startedAt: r.started_at, endedAt: r.ended_at, status: r.status, error: r.error, device: r.device });

function isoDate(value: unknown, field: string, optional: boolean): string | null {
  if (optional && (value === null || value === undefined)) return null;
  if (typeof value !== 'string' || value.length > 40 || Number.isNaN(Date.parse(value))) throw new AccountError(400, `${field} must be a date.`);
  return new Date(value).toISOString();
}
function text(value: unknown, field: string, max: number, optional = false): string | null {
  if (optional && (value === null || value === undefined)) return null;
  if (typeof value !== 'string' || value.length > max || (!optional && value.trim().length === 0)) throw new AccountError(400, `${field} is missing or too long.`);
  return value;
}

async function saveHistory(request: Request, env: AccountEnv, userId: string, now: number, readBody: ReadBody): Promise<Response> {
  const value = await readBody(request) as { sessions?: unknown };
  if (!Array.isArray(value?.sessions) || value.sessions.length === 0 || value.sessions.length > MAX_UPLOAD)
    throw new AccountError(400, `Send 1 to ${MAX_UPLOAD} sessions at a time.`);
  const statements = value.sessions.map((raw: unknown) => {
    const s = raw as Record<string, unknown>;
    if (!s || typeof s !== 'object' || typeof s.id !== 'string' || !ID.test(s.id)) throw new AccountError(400, 'Each session needs a valid id.');
    return env.DB.prepare(
      'INSERT INTO session_history(user_id,id,game_title,started_at,ended_at,status,error,device,updated_at) VALUES(?,?,?,?,?,?,?,?,?) ' +
      'ON CONFLICT(user_id,id) DO UPDATE SET game_title=excluded.game_title,started_at=excluded.started_at,ended_at=excluded.ended_at,status=excluded.status,error=excluded.error,device=excluded.device,updated_at=excluded.updated_at')
      .bind(userId, s.id, text(s.gameTitle, 'Game title', 120), isoDate(s.startedAt, 'Start time', false), isoDate(s.endedAt, 'End time', true),
        text(s.status, 'Status', 40), text(s.error, 'Error', 500, true), text(s.device ?? '', 'Device', 80, true) ?? '', now);
  });
  // Keep each player's newest 1,000 sessions.
  statements.push(env.DB.prepare('DELETE FROM session_history WHERE user_id=? AND id NOT IN (SELECT id FROM session_history WHERE user_id=? ORDER BY started_at DESC LIMIT ?)').bind(userId, userId, MAX_HISTORY));
  await env.DB.batch(statements);
  return json({ saved: value.sessions.length });
}

/** Handles /v1/account routes; returns null for any other path. */
export async function accountRoute(request: Request, env: AccountEnv, now: number, path: string, readBody: ReadBody): Promise<Response | null> {
  if (!path.startsWith('/v1/account')) return null;
  const method = request.method;
  if (path === '/v1/account/config' && method === 'GET')
    return json({ google: googleConfigured(env) ? { clientId: env.GOOGLE_CLIENT_ID } : null });
  if (path === '/v1/account/google' && method === 'POST') return signInWithGoogle(request, env, now, readBody);

  if (path === '/v1/account' && method === 'GET') {
    const { userId } = await signedIn(request, env, now);
    const user = await env.DB.prepare('SELECT email,name FROM users WHERE id=?').bind(userId).first<{ email: string; name: string }>();
    if (!user) throw new AccountError(401, 'Your sign-in has expired. Sign in with Google again.');
    return json({ user });
  }
  if (path === '/v1/account' && method === 'DELETE') {
    const { userId } = await signedIn(request, env, now);
    await env.DB.batch([
      env.DB.prepare('DELETE FROM session_history WHERE user_id=?').bind(userId),
      env.DB.prepare('DELETE FROM user_sessions WHERE user_id=?').bind(userId),
      env.DB.prepare('DELETE FROM users WHERE id=?').bind(userId),
    ]);
    return noContent();
  }
  if (path === '/v1/account/logout' && method === 'POST') {
    const { tokenHash } = await signedIn(request, env, now);
    await env.DB.prepare('DELETE FROM user_sessions WHERE token_hash=?').bind(tokenHash).run();
    return noContent();
  }
  if (path === '/v1/account/sessions' && method === 'GET') {
    const { userId } = await signedIn(request, env, now);
    const rows = await env.DB.prepare('SELECT id,game_title,started_at,ended_at,status,error,device FROM session_history WHERE user_id=? ORDER BY started_at DESC LIMIT ?')
      .bind(userId, MAX_HISTORY).all<HistoryRow>();
    return json({ sessions: rows.results.map(toSession) });
  }
  if (path === '/v1/account/sessions' && method === 'POST') {
    const { userId } = await signedIn(request, env, now);
    return saveHistory(request, env, userId, now, readBody);
  }
  const one = /^\/v1\/account\/sessions\/([A-Za-z0-9_-]{1,64})$/.exec(path);
  if (one && method === 'DELETE') {
    const { userId } = await signedIn(request, env, now);
    await env.DB.prepare('DELETE FROM session_history WHERE user_id=? AND id=?').bind(userId, one[1]).run();
    return noContent();
  }
  return json({ error: 'Route not found.' }, 404);
}

export function privacyPage(): string {
  return `<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>VR AI Director privacy</title><style>body{margin:0;background:#f8f8f7;color:#18222e;font:16px/1.6 -apple-system,BlinkMacSystemFont,"Segoe UI",Arial,sans-serif}main{max-width:680px;margin:0 auto;padding:48px 21px}h1{font-size:32px;letter-spacing:-.03em;margin:0 0 8px}h2{font-size:19px;margin:30px 0 6px}p,li{color:#4d5966}a{color:#b82a3c}</style></head><body><main>
<h1>Privacy</h1><p>How the VR AI Director desktop app and this service handle your data.</p>
<h2>Signing in with Google</h2><p>Signing in is optional. When you sign in, this service receives your Google account ID, your email address and your name from Google. It does not receive your password, and it keeps no Google access tokens. The app asks Google only for basic sign-in permissions (openid, email, profile).</p>
<h2>What is saved to your account</h2><ul><li>Your session history: the game title, start and end times, the session status, any error message, and your PC's name.</li><li>A sign-in token that expires after 90 days, stored as a hash.</li></ul><p>Recordings, stream keys and game files stay on your PC and are never uploaded.</p>
<h2>Deleting your data</h2><p>In the app, open <strong>Account</strong> and choose <strong>Delete account and history</strong>. This removes your account, its history and its sign-ins from this service immediately. Signing out removes the sign-in from that PC.</p>
<h2>Sharing</h2><p>Your data is not sold or shared. It is stored with Cloudflare, which runs this service.</p>
</main></body></html>`;
}

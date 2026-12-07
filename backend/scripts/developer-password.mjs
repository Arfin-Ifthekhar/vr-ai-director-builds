// Shared by set-developer-login.mjs and the backend tests, so the stored verifier always
// matches what the Worker computes in passwordMatches().
import { createHmac, pbkdf2Sync, randomBytes } from 'node:crypto';

export const ITERATIONS = 100_000; // Cloudflare Workers' PBKDF2 maximum.
const COMMON = new Set(['password1234', 'password12345', '123456789012', 'qwertyuiopas', 'iloveyou1234', 'letmein12345', 'vraidirector', 'vraidetector']);

export function normalizeUsername(value) { return value.trim().toLowerCase(); }

export function usernameProblem(value) {
  const name = normalizeUsername(value);
  if (!/^[a-z0-9][a-z0-9._-]{2,63}$/.test(name)) return 'Use 3–64 letters, digits, dots, dashes or underscores, starting with a letter or digit.';
  return null;
}

export function passwordProblem(password, username) {
  if (password.length < 12) return 'Use at least 12 characters. A short sentence works well.';
  if (password.length > 256) return 'Use at most 256 characters.';
  if (password.toLowerCase().includes(normalizeUsername(username))) return 'Do not include the username in the password.';
  if (new Set(password).size < 5 || COMMON.has(password.toLowerCase())) return 'That password is too easy to guess.';
  return null;
}

export function hashDeveloperPassword(password, pepper, salt = randomBytes(16)) {
  const derived = pbkdf2Sync(Buffer.from(password, 'utf8'), salt, ITERATIONS, 32, 'sha256');
  const verifier = createHmac('sha256', Buffer.from(pepper, 'utf8')).update(derived).digest('hex');
  return `pbkdf2-sha256$${ITERATIONS}$${salt.toString('base64url')}$${verifier}`;
}

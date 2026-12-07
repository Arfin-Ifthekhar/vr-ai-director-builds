CREATE TABLE IF NOT EXISTS games (
  id TEXT PRIMARY KEY NOT NULL,
  manifest TEXT NOT NULL CHECK(json_valid(manifest)),
  created_at INTEGER NOT NULL
);
CREATE TABLE IF NOT EXISTS creator_sessions (
  token_hash TEXT PRIMARY KEY NOT NULL,
  expires_at INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS sessions_expiry ON creator_sessions(expires_at);
CREATE TABLE IF NOT EXISTS auth_attempts (
  bucket TEXT PRIMARY KEY NOT NULL,
  count INTEGER NOT NULL,
  expires_at INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS attempts_expiry ON auth_attempts(expires_at);

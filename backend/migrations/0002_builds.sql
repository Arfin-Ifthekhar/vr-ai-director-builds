CREATE TABLE IF NOT EXISTS builds (
  id TEXT PRIMARY KEY NOT NULL,
  repository TEXT NOT NULL,
  ref TEXT NOT NULL,
  game_id TEXT NOT NULL,
  title TEXT NOT NULL,
  status TEXT NOT NULL,
  message TEXT NOT NULL DEFAULT '',
  run_url TEXT NOT NULL DEFAULT '',
  created_at INTEGER NOT NULL,
  updated_at INTEGER NOT NULL
);
CREATE INDEX IF NOT EXISTS builds_created ON builds(created_at);

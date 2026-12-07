// Writes SQL that adds (or refreshes) the Steam game entries in catalog/steam-games.json.
// Every entry goes through the same parseManifest check as the developer API. Usage:
//   node --import tsx scripts/seed-steam-games.ts > /tmp/steam.sql
//   npx wrangler d1 execute vr-ai-detector-catalog --remote --file /tmp/steam.sql
import { readFileSync } from 'node:fs';
import { parseManifest } from '../src/manifest';

const entries = JSON.parse(readFileSync(new URL('../catalog/steam-games.json', import.meta.url), 'utf8')) as unknown[];
const now = Math.floor(Date.now() / 1000);
const quote = (value: string) => `'${value.replaceAll("'", "''")}'`;
for (const [index, entry] of entries.entries()) {
  const game = parseManifest(entry);
  if (game.integration !== 'steam') throw new Error(`${game.id} is not a Steam entry.`);
  // A refresh keeps a status a developer already set after testing.
  console.log(`INSERT INTO games(id,manifest,created_at) VALUES(${quote(game.id)},${quote(JSON.stringify(game))},${now + index}) ` +
    `ON CONFLICT(id) DO UPDATE SET manifest=json_set(excluded.manifest,'$.compatibility',json_extract(games.manifest,'$.compatibility'));`);
}

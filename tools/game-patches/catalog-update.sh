#!/bin/zsh
set -e
S=/private/tmp/claude-501/-Users-arfinifthekhar-Desktop-capstone/29444e43-7022-4d64-bc44-bd94c61f21f3/scratchpad
cd /Users/arfinifthekhar/Desktop/capstone/VRAIDetector/backend && export PATH=~/.nvm/versions/node/v22.23.2/bin:$PATH
mkdir -p tests/_tmp && cat > tests/_tmp/pub.test.ts <<TS
import { test } from 'vitest';
import { readFileSync, writeFileSync } from 'node:fs';
import { parseManifest } from '../../src/manifest';
test('publish', () => {
  const fh = JSON.parse(readFileSync('$S/fh2/firsthand/manifest.json', 'utf8'));
  const ns = JSON.parse(readFileSync('$S/ns2/package/manifest.json', 'utf8'));
  const a = parseManifest({ ...fh, description: 'Meta First Hand sample with its own multi-camera control-room director, linked to VR AI Director. Based on github.com/islomobidov751-code/Unity-FirstHand.', compatibility: 'unverified', compatibilityNotes: 'Developer build 4ab19f1 (Unity 2022.3.22f1, MIT). When VR AI Director launches it, its web server and moderator page stay off and its AI bridge accepts this PC only. Not yet tested with a headset.' });
  const b = parseManifest({ ...ns, description: 'Meta North Star sample with its own AI camera director, linked to VR AI Director. Based on github.com/oculus-samples/Unity-NorthStar.', compatibility: 'supported', compatibilityNotes: 'Developer build fcfb83b (Unity 6000.0.59f2, MIT, Oculus XR plugin). The director never changes the player view; when VR AI Director launches it, its web viewer is reachable from this PC only. Not yet tested with a headset.' });
  writeFileSync('$S/pub.json', JSON.stringify([a, b]));
});
TS
npx vitest run tests/_tmp/pub.test.ts 2>&1 | grep -E 'passed|failed|Error'
rm -rf tests/_tmp
python3 -I - "$S" <<'PY'
import sys,json,time
s=sys.argv[1]; games=json.load(open(s+'/pub.json')); now=int(time.time())
sql=''
for g in games:
    q=json.dumps(g).replace("'","''")
    sql+=f"INSERT INTO games(id,manifest,created_at) SELECT '{g['id']}','{q}',{now} WHERE (SELECT COUNT(*) FROM games)<1000 ON CONFLICT(id) DO UPDATE SET manifest=excluded.manifest;\n"
open(s+'/pub.sql','w').write(sql)
for g in games: print(g['id'], g['compatibility'], g['version'], g['gameArchive']['url'])
PY

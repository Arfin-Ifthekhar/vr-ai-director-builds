"""Zips a finished Windows player and records the checksums the desktop app verifies.
Usage: package.py <player folder> <game id> <out folder>"""
import hashlib
import json
import os
import sys
import zipfile

from common import GAME_ID, fail

GITHUB_ASSET_LIMIT = 2 * 1024 ** 3 - 16 * 1024 ** 2  # GitHub release assets must stay under 2 GiB
SKIP_SUFFIXES = ("_BurstDebugInformation_DoNotShip", "_BackUpThisFolder_ButDontShipItWithYourGame")

player, game_id, out = sys.argv[1], sys.argv[2], sys.argv[3]
if not GAME_ID.fullmatch(game_id):
    fail("Invalid game id.")
exe = os.path.join(player, f"{game_id}.exe")
if not os.path.isfile(exe):
    fail(f"The build did not produce {game_id}.exe.")


def sha256(path: str) -> str:
    digest = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(4 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


os.makedirs(out, exist_ok=True)
archive = os.path.join(out, f"{game_id}-win64.zip")
with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
    for root, dirs, files in os.walk(player):
        dirs[:] = sorted(d for d in dirs if not d.endswith(SKIP_SUFFIXES))
        for name in sorted(files):
            path = os.path.join(root, name)
            if os.path.islink(path):
                continue
            z.write(path, os.path.relpath(path, player).replace(os.sep, "/"))
size = os.path.getsize(archive)
if size > GITHUB_ASSET_LIMIT:
    fail(f"The build is {size / 1024 ** 3:.2f} GiB; release files must be under 2 GiB.")
info = {"archive": os.path.basename(archive), "size": size, "sha256": sha256(archive),
        "executablePath": f"{game_id}.exe", "executableSha256": sha256(exe)}
with open(os.path.join(out, "build.json"), "w", encoding="utf-8") as f:
    json.dump(info, f, indent=2)
print(json.dumps(info, indent=2))

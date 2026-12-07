"""Adds the finished build to the shared game library as an Unverified game.
Usage: publish.py <folder with build.json>"""
import json
import os
import sys
import urllib.error

from common import BUILD_ID, GAME_ID, REPOSITORY, env, fail, http_json, report

folder = sys.argv[1]
build_id = env("BUILD_ID", BUILD_ID)
game_id = env("GAME_ID", GAME_ID)
repository = env("REPOSITORY", REPOSITORY)
title, tag, commit = env("TITLE"), env("TAG"), env("COMMIT")
unity, licence, version = env("UNITY"), env("LICENSE"), env("VERSION")
site, token = env("VRAID_SITE"), env("VRAID_BUILDER_TOKEN")
builds_repo = env("GITHUB_REPOSITORY", REPOSITORY)
with open(os.path.join(folder, "build.json"), encoding="utf-8") as f:
    info = json.load(f)

manifest = {
    "schemaVersion": 1,
    "id": game_id,
    "title": title,
    "description": f"Open-source VR game built automatically from github.com/{repository} with VR AI Director built in.",
    "version": version,
    "engine": "unity-mono",
    "integration": "built-in",
    "coverUrl": f"https://opengraph.githubassets.com/{commit[:7]}/{repository}",
    "websiteUrl": f"https://github.com/{repository}",
    "gameArchive": {
        "url": f"https://github.com/{builds_repo}/releases/download/{tag}/{info['archive']}",
        "sha256": info["sha256"], "destination": "", "maximumBytes": info["size"],
    },
    "executablePath": info["executablePath"],
    "executableSha256": info["executableSha256"],
    "adapterId": game_id,
    "integrationPackages": [],
    "compatibility": "unverified",
    "compatibilityNotes": f"Automatic build of {repository} at {commit[:7]} with Unity {unity} ({licence}). Test it with a headset, then mark it Supported.",
}
report("publishing", "Adding the build to the game library.")
try:
    http_json(f"{site.rstrip('/')}/v1/builder/games", token, {"buildId": build_id, "manifest": manifest}, "POST", "application/json")
except urllib.error.HTTPError as error:
    detail = error.read(2000).decode("utf-8", "replace")
    fail(f"The catalog refused the build ({error.code}): {detail}")
# The catalog itself marks the build published when it accepts the manifest above; a "published" status report is
# refused by design, so none is sent.
print("Published", game_id, version, "as Unverified")

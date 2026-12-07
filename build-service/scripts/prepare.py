"""Checks a requested game before anything is built: valid inputs, an allowed open-source licence,
a Unity project, and an available Unity build image for its exact editor version."""
import datetime
import os
import urllib.error
import urllib.parse

from common import (ALLOWED_LICENSES, BUILD_ID, GAME_ID, GIT_REF, REPOSITORY, UNITY_VERSION, env, fail, http_json,
                    http_text, report, write_output)

build_id = env("BUILD_ID", BUILD_ID)
repository = env("REPOSITORY", REPOSITORY)
ref = env("REF", GIT_REF, required=False)
game_id = env("GAME_ID", GAME_ID)
title = env("TITLE")
if len(title) > 120 or any(ord(c) < 32 for c in title):
    fail("Title must be 1-120 printable characters.")
token = os.environ.get("GH_TOKEN")
report("preparing", "Checking the repository, licence and Unity version.")

try:
    repo = http_json(f"https://api.github.com/repos/{repository}", token)
except urllib.error.HTTPError as error:
    fail(f"Repository {repository} was not found or is private ({error.code}).")
if repo.get("private"):
    fail("Only public repositories can be built.")
spdx = (repo.get("license") or {}).get("spdx_id") or "NOASSERTION"
if spdx not in ALLOWED_LICENSES:
    fail(f"Licence {spdx} does not clearly allow redistributing builds. Allowed: open-source licences such as MIT, Apache-2.0, BSD or GPL.")

ref = ref or repo.get("default_branch") or "main"
try:
    commit = http_json(f"https://api.github.com/repos/{repository}/commits/{urllib.parse.quote(ref, safe='')}", token)["sha"]
except urllib.error.HTTPError:
    fail(f"Branch, tag or commit '{ref}' was not found.")

try:
    project_version = http_text(f"https://raw.githubusercontent.com/{repository}/{commit}/ProjectSettings/ProjectVersion.txt")
except urllib.error.HTTPError:
    fail("This repository is not a Unity project (ProjectSettings/ProjectVersion.txt is missing at its root).")
unity = next((line.split(":", 1)[1].strip() for line in project_version.splitlines() if line.startswith("m_EditorVersion:")), "")
if not UNITY_VERSION.fullmatch(unity):
    fail(f"Unsupported Unity editor version '{unity}'.")

image = http_json(f"https://hub.docker.com/v2/repositories/unityci/editor/tags?page_size=5&name=ubuntu-{unity}-windows-mono", accept="application/json")
if not image or not image.get("results"):
    fail(f"There is no Windows build image for Unity {unity} yet. Try a release of the game made with a newer Unity version.")

short = commit[:7]
version = f"{datetime.datetime.now(datetime.timezone.utc):%Y.%m.%d}-{short}"
for name, value in {"commit": commit, "short": short, "unity": unity, "license": spdx, "version": version,
                    # Each build gets its own release: rebuilding the same commit gives a ZIP with a different SHA-256,
                    # so replacing a release would break catalog entries that still point at it.
                    "tag": f"{game_id}-{short}-{os.environ.get('BUILD_ID', '')[:8].lower() or 'local'}", "game_id": game_id, "repository": repository}.items():
    write_output(name, value)
report("building", f"Building {repository}@{short} with Unity {unity} ({spdx}).")
print(f"OK: {repository}@{commit} Unity {unity} licence {spdx}")

"""Shared helpers for the VR AI Director build workflow. Standard library only."""
import json
import os
import re
import sys
import urllib.error
import urllib.request

GAME_ID = re.compile(r"^[a-z0-9][a-z0-9-]{0,79}$")
REPOSITORY = re.compile(r"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})/[A-Za-z0-9._-]{1,100}$")
GIT_REF = re.compile(r"^[A-Za-z0-9][A-Za-z0-9._/-]{0,99}$")
BUILD_ID = re.compile(r"^[A-Za-z0-9_-]{16,64}$")
UNITY_VERSION = re.compile(r"^(\d{4})\.(\d+)\.(\d+)f(\d+)$")
# Licences that allow building, modifying and redistributing a game. Anything else is refused.
ALLOWED_LICENSES = {
    "MIT", "Apache-2.0", "BSD-2-Clause", "BSD-3-Clause", "ISC", "Zlib", "Unlicense", "CC0-1.0", "MPL-2.0",
    "GPL-2.0", "GPL-2.0-only", "GPL-2.0-or-later", "GPL-3.0", "GPL-3.0-only", "GPL-3.0-or-later",
    "LGPL-2.1", "LGPL-3.0", "AGPL-3.0",
}


def fail(message: str) -> None:
    print(f"::error::{message}")
    write_output("message", message)
    report("failed", message)  # the catalog keeps the first final status, so this specific reason wins
    sys.exit(1)


def write_output(name: str, value: str) -> None:
    path = os.environ.get("GITHUB_OUTPUT")
    if not path:
        return
    value = str(value).replace("\r", " ").replace("\n", " ")
    with open(path, "a", encoding="utf-8") as f:
        f.write(f"{name}={value}\n")


def env(name: str, pattern: re.Pattern | None = None, required: bool = True) -> str:
    value = os.environ.get(name, "").strip()
    if required and not value:
        fail(f"{name} is required.")
    if value and pattern is not None and not pattern.fullmatch(value):
        fail(f"{name} is not valid.")
    return value


def http_json(url: str, token: str | None = None, data: dict | None = None, method: str | None = None, accept: str = "application/vnd.github+json"):
    headers = {"Accept": accept, "User-Agent": "vr-ai-director-build-service"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    body = None
    if data is not None:
        body = json.dumps(data).encode()
        headers["Content-Type"] = "application/json"
    request = urllib.request.Request(url, data=body, headers=headers, method=method)
    with urllib.request.urlopen(request, timeout=60) as response:
        raw = response.read(4 * 1024 * 1024)
        return json.loads(raw) if raw else None


def http_text(url: str, limit: int = 65536) -> str:
    request = urllib.request.Request(url, headers={"User-Agent": "vr-ai-director-build-service"})
    with urllib.request.urlopen(request, timeout=60) as response:
        return response.read(limit).decode("utf-8", "replace")


def report(status: str, message: str = "") -> None:
    """Tells the catalog service how the build is going. Never fails the workflow itself."""
    site, token, build_id = os.environ.get("VRAID_SITE", ""), os.environ.get("VRAID_BUILDER_TOKEN", ""), os.environ.get("BUILD_ID", "")
    if not (site.startswith("https://") and token and BUILD_ID.fullmatch(build_id)):
        print("::warning::Build status not reported (service settings missing).")
        return
    run_url = f"{os.environ.get('GITHUB_SERVER_URL', 'https://github.com')}/{os.environ.get('GITHUB_REPOSITORY', '')}/actions/runs/{os.environ.get('GITHUB_RUN_ID', '')}"
    try:
        http_json(f"{site.rstrip('/')}/v1/builder/builds/{build_id}/status", token,
                  {"status": status, "message": message[:500], "runUrl": run_url}, "POST", "application/json")
    except urllib.error.URLError as error:
        print(f"::warning::Could not report build status: {error}")

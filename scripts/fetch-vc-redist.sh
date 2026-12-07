#!/usr/bin/env bash
# Fetches Microsoft's Visual C++ x64 redistributable for setup to carry, so installing needs no internet.
# The file is used unchanged and must match the SHA-256 pinned in packaging/Install-MediaRuntime.ps1,
# which setup checks again (with the Windows signature) before running it.
set -euo pipefail
PROJECT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
TARGET="$PROJECT_DIR/runtime/prerequisites/vc_redist.x64.exe"
PIN="$(sed -n "s/^\$expectedSha256 = '\([0-9A-Fa-f]\{64\}\)'.*/\1/p" "$PROJECT_DIR/packaging/Install-MediaRuntime.ps1" | tr 'A-F' 'a-f')"
[[ ${#PIN} -eq 64 ]] || { echo 'No SHA-256 pin found in Install-MediaRuntime.ps1.' >&2; exit 1; }
check() { [[ "$(shasum -a 256 "$1" | cut -d' ' -f1)" == "$PIN" ]]; }
if [[ -f "$TARGET" ]] && check "$TARGET"; then echo "Microsoft VC++ redistributable ready: $TARGET"; exit 0; fi
mkdir -p "$(dirname "$TARGET")"
curl -sSL --fail --retry 2 -o "$TARGET.download" https://aka.ms/vs/17/release/vc_redist.x64.exe
if ! check "$TARGET.download"; then
  rm -f "$TARGET.download"
  echo 'Microsoft changed vc_redist.x64.exe. Review the new version, then update the pin and minimum version in Install-MediaRuntime.ps1.' >&2
  exit 1
fi
mv "$TARGET.download" "$TARGET"
echo "Microsoft VC++ redistributable fetched and verified: $TARGET"

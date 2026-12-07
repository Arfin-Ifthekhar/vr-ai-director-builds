#!/usr/bin/env bash
# Builds artifacts/VR-AI-Director-GameBuilder-win-x64.zip: the self-contained vraid-gamebuilder.exe plus the current
# AutoDirector link file. build-release.sh runs this, so the kit on the website always matches the source.
set -euo pipefail
PROJECT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DOTNET="${DOTNET_BIN:-$PROJECT_DIR/.tools/dotnet/dotnet}"
if [[ ! -x "$DOTNET" && -z "${DOTNET_BIN:-}" ]]; then DOTNET="$(command -v dotnet || true)"; fi
[[ -n "$DOTNET" && -x "$DOTNET" ]] || { echo 'Install the .NET 10 SDK or set DOTNET_BIN to its dotnet executable.' >&2; exit 1; }
KIT="$PROJECT_DIR/artifacts/VR-AI-Director-GameBuilder-win-x64"
LINK="$PROJECT_DIR/build-service/AutoDirector-link/VRAIDirectorLink.cs"
[[ -f "$LINK" ]] || { echo "Public AutoDirector link source is missing: $LINK" >&2; exit 1; }
STAGE="$(mktemp -d)"; trap 'rm -rf "$STAGE"' EXIT
"$DOTNET" publish "$PROJECT_DIR/src/VRAIDirector.GameBuilder/VRAIDirector.GameBuilder.csproj" -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=false -o "$STAGE/publish" --nologo
mkdir -p "$STAGE/VR-AI-Director-GameBuilder-win-x64/AutoDirector-link"
cp "$STAGE/publish/vraid-gamebuilder.exe" "$STAGE/VR-AI-Director-GameBuilder-win-x64/"
cp "$LINK" "$STAGE/VR-AI-Director-GameBuilder-win-x64/AutoDirector-link/VRAIDirectorLink.cs"
mkdir -p "$PROJECT_DIR/artifacts"
rm -rf "$KIT" && cp -R "$STAGE/VR-AI-Director-GameBuilder-win-x64" "$KIT"
rm -f "$PROJECT_DIR/artifacts/VR-AI-Director-GameBuilder-win-x64.zip"
(cd "$STAGE" && zip -qr -X "$PROJECT_DIR/artifacts/VR-AI-Director-GameBuilder-win-x64.zip" VR-AI-Director-GameBuilder-win-x64)
echo "Built artifacts/VR-AI-Director-GameBuilder-win-x64.zip"

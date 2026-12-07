#!/usr/bin/env bash
set -euo pipefail
PROJECT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DOTNET="${DOTNET_BIN:-$PROJECT_DIR/.tools/dotnet/dotnet}"
if [[ ! -x "$DOTNET" && -z "${DOTNET_BIN:-}" ]]; then DOTNET="$(command -v dotnet || true)"; fi
[[ -n "$DOTNET" && -x "$DOTNET" ]] || { echo 'Install the .NET 10 SDK or set DOTNET_BIN to its dotnet executable.' >&2; exit 1; }
PUBLISH_DIR="$PROJECT_DIR/artifacts/VR-AI-Director-win-x64"
# The one place the version is set: the app project. The installer and every script read it from there.
VERSION="$(sed -n 's:.*<Version>\([0-9][0-9.]*\)</Version>.*:\1:p' "$PROJECT_DIR/src/VRAIDetector.App/VRAIDetector.App.csproj" | head -1)"
[[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || { echo "Could not read the version from VRAIDetector.App.csproj" >&2; exit 1; }
if [[ ! -f "$PROJECT_DIR/src/VRAIDetector.App/appsettings.json" ]]; then
  echo 'Public appsettings.json with the deployed catalog URL is required.' >&2; exit 1
fi
python3 - "$PUBLISH_DIR" <<'PY_CLEAN'
import pathlib,shutil,sys
p=pathlib.Path(sys.argv[1]).resolve()
if p.name!='VR-AI-Director-win-x64' or p.parent.name!='artifacts': raise SystemExit('Unsafe publish directory')
if p.exists(): shutil.rmtree(p)
PY_CLEAN
if [[ ! -f "$PROJECT_DIR/runtime/media-runtime/core/obs-filters/obs-filters.dll" || ! -f "$PROJECT_DIR/runtime/media-runtime/core/obs-qsv11/obs-qsv11.dll" || ! -f "$PROJECT_DIR/runtime/media-runtime/bin/64bit/obs-qsv-test.exe" || ! -f "$PROJECT_DIR/runtime/media-runtime/bin/64bit/obs-amf-test.exe" || ! -f "$PROJECT_DIR/runtime/corresponding-source/archives/rnnoise.tar.gz" || ! -f "$PROJECT_DIR/runtime/corresponding-source/archives/libvpl.tar.gz" || ! -f "$PROJECT_DIR/runtime/corresponding-source/archives/amf.tar.gz" ]]; then
  "$PROJECT_DIR/scripts/fetch-media-runtime.sh" --with-sources
fi
"$PROJECT_DIR/scripts/fetch-vc-redist.sh"
bash "$PROJECT_DIR/scripts/build-gamebuilder.sh"
"$DOTNET" publish "$PROJECT_DIR/src/VRAIDetector.App/VRAIDetector.App.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:PublishTrimmed=false -o "$PUBLISH_DIR" --nologo
python3 - "$PROJECT_DIR" "$PUBLISH_DIR" <<'PY'
import json,pathlib,shutil,sys
root,out=map(pathlib.Path,sys.argv[1:]); runtime=root/'runtime'/'media-runtime'
(out/'licenses'/'dotnet').mkdir(parents=True,exist_ok=True)
for name in ['LICENSE.txt','THIRD-PARTY-NOTICES.txt']:
    if (out/name).exists(): shutil.copy2(out/name,out/'licenses'/'dotnet'/name)
for folder in ['media-runtime']:
    target=out/folder
    if target.exists(): shutil.rmtree(target)
    shutil.copytree(root/'runtime'/folder,target)
for file in (runtime/'bin'/'64bit').iterdir():
    if file.is_file(): shutil.copy2(file,out/file.name)
(out/'prerequisites').mkdir(exist_ok=True)
shutil.copy2(root/'packaging'/'Install-MediaRuntime.ps1',out/'prerequisites'/'Install-MediaRuntime.ps1')
shutil.copy2(root/'packaging'/'README-WINDOWS.txt',out/'README-WINDOWS.txt')
shutil.copy2(root/'LICENSE',out/'LICENSE.txt')
shutil.copy2(root/'THIRD-PARTY-NOTICES.md',out/'THIRD-PARTY-NOTICES.md')
shutil.copy2(root/'SOURCE-DEPENDENCIES.md',out/'SOURCE-DEPENDENCIES.md')
(out/'docs').mkdir(exist_ok=True)
for name in ['WINDOWS_ACCEPTANCE.md','REVIEW_SCORECARD.md','MEDIA_IMPLEMENTATION.md','GAME_INTEGRATION.md','UPDATES.md']:
    shutil.copy2(root/'docs'/name,out/'docs'/name)
(out/'integration-packages').mkdir(exist_ok=True)
for plugin in (root/'plugins'/'artifacts').glob('vraidetector-*.zip'):
    shutil.copy2(plugin,out/'integration-packages'/plugin.name)
if (root/'licenses'/'managed').exists(): shutil.copytree(root/'licenses'/'managed',out/'licenses'/'managed',dirs_exist_ok=True)
for forbidden in ['.private','cloudflare-secrets.json','creator-credentials.txt','obs64.exe']:
    if list(out.rglob(forbidden)): raise SystemExit('Private or forbidden content in release: '+forbidden)
if not (out/'VRAIDirector.exe').is_file(): raise SystemExit('Windows apphost missing')
PY
python3 "$PROJECT_DIR/scripts/audit-media-runtime.py" --publish "$PUBLISH_DIR"
python3 "$PROJECT_DIR/scripts/generate-uninstall.py" "$PUBLISH_DIR" "$PROJECT_DIR/artifacts/owned-files.nsh"
# makensis aborts (std::bad_alloc) under the C locale, which a shell without LANG gets.
LC_ALL=en_US.UTF-8 makensis -V2 -DAPP_ICON="$PROJECT_DIR/src/VRAIDetector.App/Assets/installer.ico" -DUNINSTALL_MANIFEST="$PROJECT_DIR/artifacts/owned-files.nsh" -DRELEASE_DIR="$PUBLISH_DIR" -DVC_REDIST="$PROJECT_DIR/runtime/prerequisites/vc_redist.x64.exe" -DVERSION="$VERSION" -DOUTPUT_EXE="$PROJECT_DIR/artifacts/VR-AI-Director-Setup-$VERSION.exe" "$PROJECT_DIR/packaging/installer.nsi"
python3 "$PROJECT_DIR/scripts/package-release.py"
python3 "$PROJECT_DIR/scripts/verify-release.py"

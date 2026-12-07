#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
DOTNET="${DOTNET:-$PWD/.tools/dotnet/dotnet}"
DEPS="$PWD/plugins/dependencies"
ARTIFACTS="$PWD/plugins/artifacts"
mkdir -p "$DEPS/bepinex/BepInEx/core" "$DEPS/unity/lib/netstandard2.0" "$ARTIFACTS"
BEPINEX_ZIP="$DEPS/BepInEx_win_x64_5.4.23.6.zip"
UNITY_NUPKG="$DEPS/unityengine.modules.2021.3.33.nupkg"
if [[ ! -f "$BEPINEX_ZIP" ]]; then
  curl --fail --location --retry 3 --proto '=https' --tlsv1.2 \
    'https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_win_x64_5.4.23.6.zip' -o "$BEPINEX_ZIP"
fi
if [[ ! -f "$UNITY_NUPKG" ]]; then
  curl --fail --location --retry 3 --proto '=https' --tlsv1.2 \
    'https://api.nuget.org/v3-flatcontainer/unityengine.modules/2021.3.33/unityengine.modules.2021.3.33.nupkg' -o "$UNITY_NUPKG"
fi
printf '%s  %s\n' '6c57a714a892efb4e9e1fef63d608a3391f30ec984031c465404e4ee381a0755' "$BEPINEX_ZIP" 'd32d34526d89958c63220d3a5ce26c5c44c11bfd411a2e1fbc3200088ef160c4' "$UNITY_NUPKG" | shasum -a 256 -c -
rm -f "$DEPS/bepinex/BepInEx/core/BepInEx.dll"
unzip -p "$BEPINEX_ZIP" BepInEx/core/BepInEx.dll > "$DEPS/bepinex/BepInEx/core/BepInEx.dll"
for module in UnityEngine UnityEngine.CoreModule UnityEngine.PhysicsModule UnityEngine.JSONSerializeModule UnityEngine.IMGUIModule; do
  rm -f "$DEPS/unity/lib/netstandard2.0/$module.dll"
  unzip -p "$UNITY_NUPKG" "lib/netstandard2.0/$module.dll" > "$DEPS/unity/lib/netstandard2.0/$module.dll"
done
"$DOTNET" build plugins/UnityDirector/VRAIDetector.UnityDirector.csproj -c Release --nologo
python3 - <<'PY'
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED
import hashlib, shutil
root = Path.cwd()
artifacts = root / 'plugins/artifacts'
source = root / 'plugins/UnityDirector/bin/Release/netstandard2.0/VRAIDetector.UnityDirector.dll'
package = artifacts / 'vraidetector-director-plugin-1.2.0.zip'
with ZipFile(package, 'w', ZIP_DEFLATED, compresslevel=9) as z:
    z.write(source, 'BepInEx/plugins/VRAIDetector.UnityDirector.dll')
shutil.copy2(root / 'plugins/dependencies/BepInEx_win_x64_5.4.23.6.zip', artifacts / 'BepInEx_win_x64_5.4.23.6.zip')
with (artifacts / 'SHA256SUMS').open('w') as f:
    for name in ('BepInEx_win_x64_5.4.23.6.zip', 'vraidetector-director-plugin-1.2.0.zip'):
        path = artifacts / name
        f.write(f'{hashlib.sha256(path.read_bytes()).hexdigest()}  {name}\n')
PY

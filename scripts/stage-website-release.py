#!/usr/bin/env python3
"""Stages a built release for the website (Cloudflare static assets, 25 MiB per-file limit).

Players download one file, the installer, which carries everything the app needs. Everything for
developers (source, the media source dependencies, the Game Builder and the checksums) goes into one
Developer & source kit ZIP. Large files are stored as 20 MiB parts that the Worker joins back together.
Writes the metadata the Worker and the in-app update check read. Run after scripts/build-release.sh,
then test and deploy the backend.

    python3 scripts/stage-website-release.py 0.2.0
"""
from pathlib import Path
import hashlib, json, re, sys, zipfile

ROOT = Path(__file__).resolve().parent.parent
ART, ASSETS, BACKEND = ROOT / 'artifacts', ROOT / 'delivery-assets', ROOT / 'backend'
SITE = 'https://download.vr-ai-director.workers.dev'
PART = 20 * 1024 * 1024

version = sys.argv[1] if len(sys.argv) == 2 else sys.exit('usage: stage-website-release.py <version>')
if not re.fullmatch(r'(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)', version): sys.exit('Version must look like 1.2.3')
project = (ROOT / 'src/VRAIDetector.App/VRAIDetector.App.csproj').read_text()
if not re.search(rf'<Version>{re.escape(version)}</Version>', project):
    sys.exit('Requested version differs from VRAIDetector.App.csproj')
installer, source = f'VR-AI-Director-Setup-{version}.exe', f'VR-AI-Director-Source-{version}.zip'
dependencies = f'VR-AI-Director-SourceDependencies-{version}.zip'
game_builder = 'VR-AI-Director-GameBuilder-win-x64.zip'   # tools for building games on another PC (docs/LOCAL_GAME_BUILDS.md)
for name in (installer, source, dependencies, game_builder, 'SHA256SUMS'):
    if not (ART / name).is_file(): sys.exit(f'Missing build output: artifacts/{name}. Run scripts/build-release.sh first.')

def sha256(path: Path) -> str:
    h = hashlib.sha256()
    with path.open('rb') as f:
        for block in iter(lambda: f.read(4 << 20), b''): h.update(block)
    return h.hexdigest()

sums = {line.split()[1]: line.split()[0] for line in (ART / 'SHA256SUMS').read_text().splitlines() if line.strip()}
sums[game_builder] = sha256(ART / game_builder)   # built separately, so it is not in the release SHA256SUMS yet
for name in (installer, source, dependencies):
    if sums.get(name) != sha256(ART / name): sys.exit(f'{name} does not match artifacts/SHA256SUMS. Rebuild before publishing.')
sums.pop('VR-AI-Director-win-x64.zip', None)   # the portable ZIP is not published on the website

# The archive embeds a safe, current-version projection. Exact Developer Kit size and
# checksums are only known after the archive exists, so this staging pass supplies them.
with zipfile.ZipFile(ART / source) as archive:
    if archive.testzip() is not None: sys.exit('Source ZIP is corrupt')
    prefix = 'VR-AI-Director-Source/'
    try:
        projected_release = json.loads(archive.read(prefix + 'backend/release.json'))
        projected_files = json.loads(archive.read(prefix + 'backend/src/release-files.json'))
    except (KeyError, ValueError) as error:
        sys.exit(f'Source ZIP is missing current backend projection: {error}')
    if (projected_release.get('version') != version or projected_release.get('downloadUrl') is not None
            or projected_release.get('sha256') is not None or projected_files.get('installer') != installer
            or projected_files.get('developerKit') != f'VR-AI-Director-DeveloperKit-{version}.zip'
            or not projected_files.get('_stagingRequired')):
        sys.exit('Source ZIP metadata is stale or already staged. Rebuild the release before staging.')
    projected_parts = [
        {'name': name, 'size': (ART / name).stat().st_size,
         'parts': [f'/release/{prefix}-{version}.{i:03d}'
                   for i in range(((ART / name).stat().st_size + PART - 1) // PART)]}
        for name, prefix in ((installer, 'setup'), (game_builder, 'gamebuilder'))
    ]
    if projected_files.get('gameBuilder') != game_builder or projected_files.get('split') != projected_parts:
        sys.exit('Source ZIP projected file sizes or part names differ from built artifacts. Rebuild before staging.')
    if (prefix + 'runtime/media-runtime/data/libobs/default.effect' not in archive.namelist()
            or prefix + 'build-service/unity-package/com.vraidirector.director/package.json' not in archive.namelist()
            or prefix + 'build-service/AutoDirector-link/VRAIDirectorLink.cs' not in archive.namelist()):
        sys.exit('Source ZIP lacks required media effects, Unity package or AutoDirector link. Rebuild the release.')
    with zipfile.ZipFile(ART / game_builder) as built_builder:
        if (archive.read(prefix + 'build-service/AutoDirector-link/VRAIDirectorLink.cs')
                != built_builder.read('VR-AI-Director-GameBuilder-win-x64/AutoDirector-link/VRAIDirectorLink.cs')):
            sys.exit('Game Builder link differs from archived source. Rebuild the release.')

# One ZIP with everything a developer needs. Its parts are already compressed, so they are stored as is.
kit = f'VR-AI-Director-DeveloperKit-{version}.zip'
readme = f"""VR AI Director {version} - Developer & source kit

Players only need VR-AI-Director-Setup-{version}.exe. This kit is for developers:

  {source}
      The app, server, plugins, tests and build scripts.
  {dependencies}
      Corresponding source for the bundled media runtime (OBS libobs and its libraries).
  {game_builder}
      vraid-gamebuilder, for building supported Unity games on a Windows PC. See docs/LOCAL_GAME_BUILDS.md in the source.
  SHA256SUMS
      SHA-256 checksums of the installer and every file above. Check them before use.

To run the source archive's backend distribution tests, unpack it and copy the files above
plus the separately downloaded, checksum-verified installer into its artifacts/ folder.
Run scripts/stage-website-release.py {version} there, then cd backend && npm ci && npm test.
This produces local staged assets and current backend JSON; it does not deploy anything.
"""
sums_text = ''.join(f'{h}  {n}\n' for n, h in sums.items())
with zipfile.ZipFile(ART / kit, 'w', zipfile.ZIP_STORED, allowZip64=True) as z:
    folder = f'VR-AI-Director-DeveloperKit-{version}/'
    z.writestr(folder + 'README.txt', readme)
    z.writestr(folder + 'SHA256SUMS', sums_text)
    for name in (source, dependencies, game_builder): z.write(ART / name, folder + name)
with zipfile.ZipFile(ART / kit) as z:
    if z.testzip() is not None: raise SystemExit('The developer kit ZIP is corrupt')
    for name in (source, dependencies, game_builder):
        with z.open(folder + name) as inner:
            h = hashlib.sha256()
            for block in iter(lambda: inner.read(4 << 20), b''): h.update(block)
        if h.hexdigest() != sums[name]: raise SystemExit(f'{name} changed inside the developer kit')
sums[kit] = sha256(ART / kit)

release_dir = ASSETS / 'release'
release_dir.mkdir(parents=True, exist_ok=True)
for old in release_dir.iterdir():
    if old.is_file(): old.unlink()          # previous release's parts only; this folder holds nothing else

def split(name: str, prefix: str) -> dict:
    parts = []
    with (ART / name).open('rb') as f:
        for index, block in enumerate(iter(lambda: f.read(PART), b'')):
            part = f'{prefix}-{version}.{index:03d}'
            (release_dir / part).write_bytes(block)
            parts.append('/release/' + part)
    joined = hashlib.sha256()
    for part in parts:
        with (ASSETS / part.lstrip('/')).open('rb') as f:
            for block in iter(lambda: f.read(4 << 20), b''): joined.update(block)
    if joined.hexdigest() != sums[name]: raise SystemExit(f'Split parts do not rejoin to {name}')
    return {'name': name, 'size': (ART / name).stat().st_size, 'parts': parts}

installer_entry, kit_entry = split(installer, 'setup'), split(kit, 'devkit')
builder_entry = split(game_builder, 'gamebuilder')   # still served on its own: the game-PC guides link to it
(ASSETS / 'SHA256SUMS').write_text(''.join(f'{h}  {n}\n' for n, h in sums.items()))
size = installer_entry['size']
parts = installer_entry['parts']
(BACKEND / 'src' / 'release-files.json').write_text(json.dumps({
    'installer': installer, 'developerKit': kit, 'gameBuilder': game_builder,
    'split': [installer_entry, kit_entry, builder_entry],
}, indent=2) + '\n')
(BACKEND / 'release.json').write_text(json.dumps({
    'version': version, 'downloadUrl': f'{SITE}/downloads/{installer}', 'sha256': sums[installer],
}, indent=2) + '\n')
print(f'Staged {installer} ({size:,} bytes, {len(parts)} parts), {kit} '
      f'({kit_entry["size"]:,} bytes, {len(kit_entry["parts"])} parts), {game_builder} and SHA256SUMS.')
print('Next: cd backend && npm test && npx wrangler deploy')

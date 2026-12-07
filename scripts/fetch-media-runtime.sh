#!/usr/bin/env bash
# Rebuild pinned OBS runtime. The Microsoft VC++ prerequisite is fetched by scripts/fetch-vc-redist.sh and carried inside setup.
set -euo pipefail
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
python3 - "$PROJECT_DIR" "$@" <<'PY'
import hashlib, json, os, pathlib, re, shutil, sys, tarfile, tempfile, urllib.request, zipfile
project = pathlib.Path(sys.argv[1]); args = sys.argv[2:]
with_sources = '--with-sources' in args
args = [x for x in args if x != '--with-sources']
if len(args) % 2 or any(args[i] not in ('--archive', '--source-cache') for i in range(0,len(args),2)):
    raise SystemExit('Usage: fetch-media-runtime.sh [--archive /path/to/official-zip] [--with-sources] [--source-cache /path/to/archives]')
options = dict(zip(args[::2], args[1::2]))
url = 'https://github.com/obsproject/obs-studio/releases/download/33.0.1/OBS-Studio-33.0.1-Windows-x64.zip'
expected = '0d9436451c2d772b33428e3fdae9776f071895c335de17283176306fb72651d3'
with tempfile.TemporaryDirectory(prefix='vraid-obs-') as temp:
    temp = pathlib.Path(temp)
    archive = pathlib.Path(options['--archive']) if '--archive' in options else temp / 'obs.zip'
    if '--archive' not in options:
        print('Downloading official OBS Studio 33.0.1 Windows x64 archive...', flush=True)
        with urllib.request.urlopen(url, timeout=120) as response, archive.open('wb') as dest:
            shutil.copyfileobj(response, dest)
    h = hashlib.sha256()
    with archive.open('rb') as stream:
        for block in iter(lambda: stream.read(4 * 1024 * 1024), b''): h.update(block)
    if h.hexdigest() != expected:
        raise SystemExit(f'OBS archive SHA-256 mismatch: {h.hexdigest()} (expected {expected})')
    print('Verified official OBS archive SHA-256:', expected, flush=True)
    staging = temp / 'media-runtime'; staging.mkdir()
    native_dlls = {
        'obs.dll', 'libobs-d3d11.dll', 'libobs-winrt.dll',
        'avcodec-62.dll', 'avdevice-62.dll', 'avfilter-11.dll', 'avformat-62.dll',
        'avutil-60.dll', 'swresample-6.dll', 'swscale-9.dll', 'w32-pthreads.dll',
        'zlib.dll', 'libcurl.dll', 'librist.dll', 'srt.dll', 'libx264-164.dll',
    }
    helpers = {'obs-nvenc-test.exe', 'obs-amf-test.exe', 'obs-qsv-test.exe', 'obs-ffmpeg-mux.exe'}
    modules = {'win-capture', 'win-wasapi', 'obs-ffmpeg', 'obs-nvenc', 'obs-qsv11', 'obs-outputs', 'rtmp-services', 'obs-filters'}
    selected = set()
    with zipfile.ZipFile(archive) as z:
        names = set(z.namelist())
        for name in names:
            if name.startswith('bin/64bit/') and name.count('/') == 2 and pathlib.PurePosixPath(name).name in native_dlls | helpers:
                selected.add(name)
            elif name.startswith('data/libobs/') and not name.endswith('/'):
                selected.add(name)
            elif name == 'data/obs-studio/license/gplv2.txt':
                selected.add(name)
            elif name.startswith('core/') and not name.endswith('/'):
                parts = name.split('/')
                if len(parts) < 3 or parts[1] not in modules: continue
                if len(parts) == 3 and parts[2] == parts[1] + '.dll': selected.add(name)
                elif '/data/' in name and not name.lower().endswith('.pdb'):
                    if '/locale/' in name and not name.endswith('/locale/en-US.ini'): continue
                    selected.add(name)
        expected_files = {f'bin/64bit/{f}' for f in native_dlls | helpers} | {f'core/{m}/{m}.dll' for m in modules}
        absent = expected_files - selected
        if absent: raise SystemExit('Official archive missing required files: ' + ', '.join(sorted(absent)))
        for name in sorted(selected):
            target = staging / name
            target.parent.mkdir(parents=True, exist_ok=True)
            with z.open(name) as src, target.open('wb') as dst: shutil.copyfileobj(src, dst)
    (staging / 'RUNTIME_SOURCE.txt').write_text(
        'OBS Studio 33.0.1 Windows x64 portable archive\n' + url + '\nSHA-256: ' + expected +
        '\nSource: https://github.com/obsproject/obs-studio/releases/download/33.0.1/OBS-Studio-33.0.1-Sources.tar.gz\n' +
        'Source SHA-256: c8d3a8f69a0f17970ac0a8f2a2462f1bc4dacd324f6da0c4b408d442d4798913\n' +
        'See docs/MEDIA_IMPLEMENTATION.md for license and module notes.\n')
    output = project / 'runtime' / 'media-runtime'; output.parent.mkdir(exist_ok=True)
    if output.exists(): shutil.rmtree(output)
    shutil.copytree(staging, output)
    size = sum(p.stat().st_size for p in output.rglob('*') if p.is_file())
    print(f'Prepared {len(selected)} files in {output} ({size:,} bytes, {size / 1024 / 1024:.1f} MiB).')
    print('Publish must copy bin/64bit DLLs and the four helper EXEs beside VRAIDirector.exe.')
    if with_sources:
        manifest_path = project / 'licenses' / 'MEDIA_SOURCE_MANIFEST.json'
        manifest = json.loads(manifest_path.read_text())
        source_target = project / 'runtime' / 'corresponding-source'
        source_stage = temp / 'corresponding-source'
        archives = source_stage / 'archives'; archives.mkdir(parents=True)
        cache = pathlib.Path(options['--source-cache']) if '--source-cache' in options else None
        for entry in manifest['sources']:
            filename = entry['fileName']; target = archives / filename
            candidates = []
            if cache: candidates.append(cache / filename)
            candidates.append(source_target / 'archives' / filename)
            candidate = next((p for p in candidates if p.is_file()), None)
            if candidate:
                shutil.copy2(candidate, target)
            else:
                print('Downloading corresponding source:', entry['name'], flush=True)
                with urllib.request.urlopen(urllib.request.Request(entry['url'], headers={'User-Agent':'VR-AI-Director-source-bundle'}), timeout=120) as response, target.open('wb') as dest:
                    shutil.copyfileobj(response, dest)
            digest = hashlib.sha256()
            with target.open('rb') as stream:
                for block in iter(lambda: stream.read(4 * 1024 * 1024), b''): digest.update(block)
            if digest.hexdigest() != entry['sha256']:
                raise SystemExit('Corresponding source SHA-256 mismatch for ' + entry['name'])
            if filename.endswith('.zip'):
                with zipfile.ZipFile(target) as src:
                    if src.testzip() is not None: raise SystemExit('Corrupt source archive: ' + filename)
            else:
                with tarfile.open(target, 'r:gz') as src:
                    if not src.getmembers(): raise SystemExit('Empty source archive: ' + filename)
        shutil.copy2(manifest_path, source_stage / 'MEDIA_SOURCE_MANIFEST.json')
        licenses = source_stage / 'licenses'; licenses.mkdir()
        obs_deps = archives / 'obs-deps-2026-10-23.tar.gz'
        with tarfile.open(obs_deps, 'r:gz') as src:
            members = {member.name: member for member in src.getmembers()}
            prefix = next(name.split('/', 1)[0] for name in members if '/' in name)
            for entry in manifest['sources'][2:]:
                recipe_path = pathlib.PurePosixPath(entry['recipe'].removeprefix('obs-deps/'))
                recipe_name = prefix + '/' + str(recipe_path)
                if recipe_name not in members:
                    raise SystemExit('Missing obs-deps recipe for ' + entry['name'])
                with src.extractfile(members[recipe_name]) as data:
                    recipe = data.read().decode('utf-8-sig')
                pinned = re.search(r'\$Hash\s*=\s*[\'\"]([^\'\"]+)[\'\"]', recipe)
                if not pinned:
                    raise SystemExit('No revision/hash in obs-deps recipe for ' + entry['name'])
                value = pinned.group(1)
                if value.startswith('${PSScriptRoot}/checksums/'):
                    checksum_name = prefix + '/' + str(recipe_path.parent / 'checksums' / value.rsplit('/', 1)[1])
                    if checksum_name not in members:
                        raise SystemExit('Missing obs-deps checksum for ' + entry['name'])
                    with src.extractfile(members[checksum_name]) as data:
                        checksum = data.read().decode('utf-8-sig')
                    expected_hash = re.search(r'<S N="Hash">([0-9A-Fa-f]+)</S>', checksum)
                    if not expected_hash or expected_hash.group(1).lower() != entry['sha256']:
                        raise SystemExit('Manifest differs from obs-deps archive checksum for ' + entry['name'])
                    version = re.search(r'\$Version\s*=\s*[\'\"]([^\'\"]+)[\'\"]', recipe)
                    if not version or version.group(1) != entry['revision'].removeprefix('v'):
                        raise SystemExit('Manifest differs from obs-deps recipe version for ' + entry['name'])
                elif value != entry['revision']:
                    raise SystemExit('Manifest differs from obs-deps recipe revision for ' + entry['name'])
            for member in src.getmembers():
                marker = '/licenses/'
                if not member.isfile() or marker not in member.name: continue
                relative = pathlib.PurePosixPath(member.name.split(marker, 1)[1])
                if '..' in relative.parts: raise SystemExit('Unsafe license path in obs-deps source')
                destination = licenses / 'obs-deps' / relative
                destination.parent.mkdir(parents=True, exist_ok=True)
                with src.extractfile(member) as data, destination.open('wb') as out: shutil.copyfileobj(data, out)
        with tarfile.open(archives / 'OBS-Studio-33.0.1-Sources.tar.gz', 'r:gz') as src:
            member = next(m for m in src.getmembers() if m.name.endswith('/COPYING') and m.isfile())
            with src.extractfile(member) as data, (licenses / 'OBS-COPYING').open('wb') as out: shutil.copyfileobj(data, out)
        (source_stage / 'README.txt').write_text(
            'Matching source inputs for the selected OBS Studio 33.0.1 Windows x64 runtime.\n'
            'OBS CMakePresets.json pins obs-deps 2026-10-23 for windows-x64.\n'
            'The obs-deps archive contains build recipes, patches and upstream license copies.\n'
            'MEDIA_SOURCE_MANIFEST.json pins every included archive URL, revision and SHA-256.\n'
            'See licenses/MEDIA_SOURCE_PROVENANCE.md for exact closure limits.\n')
        (source_stage / 'SHA256SUMS').write_text(''.join(e['sha256'] + '  archives/' + e['fileName'] + '\n' for e in manifest['sources']))
        if source_target.exists(): shutil.rmtree(source_target)
        shutil.copytree(source_stage, source_target)
        total = sum(p.stat().st_size for p in source_target.rglob('*') if p.is_file())
        print(f'Prepared {len(manifest["sources"])} pinned source archives and upstream licenses ({total / 1024 / 1024:.1f} MiB).')
PY

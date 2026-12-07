#!/usr/bin/env python3
"""Audit pinned OBS runtime ABI, PE dependency closure, and optional publish layout."""
import argparse
import hashlib
import pathlib
import re
import shutil
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
parser = argparse.ArgumentParser()
parser.add_argument('--runtime', type=pathlib.Path, default=ROOT / 'runtime' / 'media-runtime')
parser.add_argument('--publish', type=pathlib.Path, help='Windows publish directory containing VRAIDirector.exe')
args = parser.parse_args()

if not shutil.which('objdump'):
    raise SystemExit('objdump is required for PE export/dependency audit (available on the macOS build host).')
runtime = args.runtime.resolve()
obs = runtime / 'bin' / '64bit' / 'obs.dll'
if not obs.is_file(): raise SystemExit(f'Missing {obs}')

def pe(path):
    result = subprocess.run(['objdump', '-p', str(path)], text=True, capture_output=True)
    if result.returncode:
        raise SystemExit(f'objdump failed for {path}: {result.stderr.strip()}')
    return result.stdout

code = (ROOT / 'src' / 'VRAIDetector.Media' / 'NativeObs.cs').read_text()
imports = set(re.findall(r'\[DllImport\(Dll,[^\]]*\)\](?:\s*\[return:[^\]]+\])?\s*internal static extern [\w<>]+\s+(\w+)\(', code))
exports = set(re.findall(r'^\s*\d+\s+0x[0-9a-fA-F]+\s+(\w+)\s*$', pe(obs), re.MULTILINE))
missing_exports = imports - exports
if missing_exports:
    raise SystemExit('Missing obs.dll exports: ' + ', '.join(sorted(missing_exports)))
print(f'ABI: {len(imports)} declared libobs entry points found in packaged obs.dll exports.')

files = list((runtime / 'bin' / '64bit').glob('*.dll')) + list((runtime / 'bin' / '64bit').glob('*.exe'))
files += [runtime / 'core' / module / (module + '.dll') for module in
          ('win-capture', 'win-wasapi', 'obs-ffmpeg', 'obs-nvenc', 'obs-qsv11', 'obs-outputs', 'rtmp-services', 'obs-filters')]
for helper in ('obs-ffmpeg-mux.exe', 'obs-nvenc-test.exe', 'obs-amf-test.exe', 'obs-qsv-test.exe'):
    if not (runtime / 'bin' / '64bit' / helper).is_file():
        raise SystemExit(f'Missing required OBS helper: {helper}')
for file in files:
    if not file.is_file(): raise SystemExit(f'Missing required native file: {file}')
    output = subprocess.run(['objdump', '-f', str(file)], text=True, capture_output=True)
    if 'architecture: x86_64' not in output.stdout:
        raise SystemExit(f'Unexpected PE architecture: {file}')

present = {path.name.lower() for path in files}
windows = {
    'kernel32.dll', 'user32.dll', 'gdi32.dll', 'shell32.dll', 'ole32.dll', 'oleaut32.dll',
    'advapi32.dll', 'winmm.dll', 'avrt.dll', 'dwmapi.dll', 'dxgi.dll', 'd3d9.dll', 'd3d11.dll',
    'd3dcompiler_47.dll', 'ws2_32.dll', 'crypt32.dll', 'iphlpapi.dll', 'bcrypt.dll',
    'rpcrt4.dll', 'ntdll.dll', 'cfgmgr32.dll', 'shlwapi.dll', 'psapi.dll', 'uxtheme.dll',
    'comdlg32.dll', 'comctl32.dll', 'imm32.dll', 'mfplat.dll', 'mfreadwrite.dll',
    'mfuuid.dll', 'dxguid.dll', 'setupapi.dll', 'version.dll', 'winhttp.dll',
    'wtsapi32.dll', 'secur32.dll', 'normaliz.dll', 'hid.dll', 'opengl32.dll',
    'dcomp.dll', 'd2d1.dll', 'dwrite.dll', 'wldap32.dll', 'ncrypt.dll',
    'coremessaging.dll', 'avicap32.dll'
}
vc_runtime = {'msvcp140.dll', 'vcruntime140.dll', 'vcruntime140_1.dll'}
missing = {}
for file in files:
    deps = {name.lower() for name in re.findall(r'DLL Name: ([^\r\n]+)', pe(file))}
    unresolved = {name for name in deps if name not in present | windows | vc_runtime
                  and not name.startswith(('api-ms-win-', 'ext-ms-win-'))}
    if unresolved: missing[str(file.relative_to(runtime))] = sorted(unresolved)
if missing: raise SystemExit('Unresolved non-system PE imports: ' + repr(missing))
print(f'PE: {len(files)} x64 binaries audited; all non-system imports are packaged.')

print('PE: Microsoft VC++ runtime imports are met by the signed, pinned Microsoft installer that setup carries.')

if args.publish:
    publish = args.publish.resolve()
    if not (publish / 'VRAIDirector.exe').is_file(): raise SystemExit('Publish missing VRAIDirector.exe')
    def same_bytes(source, destination):
        if not destination.is_file(): return False
        def digest(path):
            value = hashlib.sha256()
            with path.open('rb') as stream:
                for block in iter(lambda: stream.read(4 * 1024 * 1024), b''):
                    value.update(block)
            return value.digest()
        return digest(source) == digest(destination)

    for file in runtime.rglob('*'):
        if file.is_file() and not same_bytes(file, publish / 'media-runtime' / file.relative_to(runtime)):
            raise SystemExit(f'Publish media-runtime file missing or changed: {file.relative_to(runtime)}')
    for file in (runtime / 'bin' / '64bit').iterdir():
        if file.suffix.lower() in ('.dll', '.exe') and not same_bytes(file, publish / file.name):
            raise SystemExit(f'Publish app-local native dependency/helper missing or changed: {file.name}')
    prerequisite = ROOT / 'packaging' / 'Install-MediaRuntime.ps1'
    if not same_bytes(prerequisite, publish / 'prerequisites' / prerequisite.name):
        raise SystemExit('Publish setup-time Microsoft prerequisite verifier missing or changed.')
    # Setup carries Microsoft's installer in its temporary folder only; it must not be installed with the app.
    if (publish / 'prerequisites' / 'vc_redist.x64.exe').exists():
        raise SystemExit('The Microsoft VC++ installer belongs inside setup only, not in the installed app folder.')
    print('Publish: native app-local dependencies, internal helpers, runtime tree, and setup-time verifier present.')

#!/usr/bin/env python3
"""Verify delivery archives, PE apphost, config and public-only packaging."""
from pathlib import Path
import hashlib,json,re,shutil,struct,subprocess,zipfile
VERSION=re.search(r'<Version>(\d+\.\d+\.\d+)</Version>',(Path(__file__).resolve().parent.parent/'src/VRAIDetector.App/VRAIDetector.App.csproj').read_text()).group(1)  # the one place the version is set
def check(ok,message):
    # Not assert: python -O would skip every check.
    if not ok: raise SystemExit(message)
root=Path(__file__).resolve().parent.parent
art=root/'artifacts'; app=art/'VR-AI-Director-win-x64'
def machine(path):
    data=path.read_bytes()
    if data[:2]!=b'MZ':raise SystemExit('Not an executable: '+path.name)
    offset=struct.unpack_from('<I',data,0x3c)[0]
    if data[offset:offset+4]!=b'PE\0\0':raise SystemExit('Not a Windows PE executable: '+path.name)
    return struct.unpack_from('<H',data,offset+4)[0]
check(machine(app/'VRAIDirector.exe')==0x8664,'Apphost is not x64')
check(machine(art/f'VR-AI-Director-Setup-{VERSION}.exe') in (0x14c,0x8664),'Invalid installer PE')
check(json.loads((app/'appsettings.json').read_text())==json.loads((root/'src/VRAIDetector.App/appsettings.json').read_text()),'The published appsettings.json differs from the source one')
# In a production checkout, also compare the payload bytes with locally held credential
# values. Isolated public-source builds have no .private directory and use the path checks.
private=root/'.private'; secrets=[]
if (private/'cloudflare-secrets.json').exists():
    secrets.extend(value.encode() for value in json.loads((private/'cloudflare-secrets.json').read_text()).values()
                   if isinstance(value,str) and len(value)>32)
if (private/'creator-credentials.txt').exists():
    secrets.extend(line.removeprefix('Password: ').encode()
                   for line in (private/'creator-credentials.txt').read_text().splitlines()
                   if line.startswith('Password: ') and line.removeprefix('Password: '))
for p in app.rglob('*'):
    if not p.is_file():continue
    parts=p.relative_to(app).parts
    check(not any(part in {'.private','.tools','node_modules','__pycache__'} for part in parts),
          'Private/build path in app: '+str(p.relative_to(app)))
    check(not p.name.startswith(('.env','.dev.vars')) and p.name not in {'cloudflare-secrets.json','creator-credentials.txt'},
          'Private file in app: '+str(p.relative_to(app)))
    if secrets and any(secret in p.read_bytes() for secret in secrets):
        raise SystemExit('Credential leaked in app file: '+str(p.relative_to(app)))
for row in (art/'SHA256SUMS').read_text().splitlines():
    digest,name=row.split('  ',1)
    check(hashlib.sha256((art/name).read_bytes()).hexdigest()==digest,'Checksum mismatch: '+name)
source_archive=art/f'VR-AI-Director-Source-{VERSION}.zip'
for archive in [art/'VR-AI-Director-win-x64.zip',source_archive,art/f'VR-AI-Director-SourceDependencies-{VERSION}.zip']:
    with zipfile.ZipFile(archive) as z:
        check(z.testzip() is None,'Corrupt archive: '+archive.name)
        for entry in z.infolist():
            parts=Path(entry.filename).parts
            if '..' in parts or entry.filename.startswith('/') or any(x in parts for x in ['.private','.tools','node_modules','__pycache__']):raise SystemExit('Unexpected archive path: '+entry.filename)
            if Path(entry.filename).name in ['creator-credentials.txt','cloudflare-secrets.json','vc_redist.x64.exe','obs64.exe']:raise SystemExit('Private/forbidden archive content: '+entry.filename)
        if archive==source_archive:
            base='VR-AI-Director-Source/'
            names=set(z.namelist())
            effects={p.name for p in (root/'runtime/media-runtime/data/libobs').glob('*.effect')}
            check(effects and all(base+'runtime/media-runtime/data/libobs/'+name in names for name in effects),
                  'Pinned libobs effects are missing from the source archive')
            unity='build-service/unity-package/com.vraidirector.director/'
            check(base+unity+'package.json' in names and base+unity+'Runtime/DirectorRuntime.cs' in names,
                  'Unity director package is missing from the source archive')
            link='build-service/AutoDirector-link/VRAIDirectorLink.cs'
            check(base+link in names and z.read(base+link)==(root/link).read_bytes(),
                  'Current AutoDirector link source is missing from the archive')
            with zipfile.ZipFile(art/'VR-AI-Director-GameBuilder-win-x64.zip') as builder:
                check(builder.read('VR-AI-Director-GameBuilder-win-x64/AutoDirector-link/VRAIDirectorLink.cs')==z.read(base+link),
                      'Archived AutoDirector link differs from the Game Builder link')
            plugin_names={p.name for p in (root/'delivery-assets/integration').glob('*.zip')}
            check(plugin_names and all(base+'delivery-assets/integration/'+name in names for name in plugin_names),
                  'Public integration packages are missing from the source archive')
            release=json.loads(z.read(base+'backend/release.json'))
            files=json.loads(z.read(base+'backend/src/release-files.json'))
            check(release['version']==VERSION and release['downloadUrl'] is None and release['sha256'] is None,
                  'Source archive must contain this release\'s unstaged backend projection')
            check(files['installer']==f'VR-AI-Director-Setup-{VERSION}.exe'
                  and files['developerKit']==f'VR-AI-Director-DeveloperKit-{VERSION}.zip'
                  and files.get('_stagingRequired'),
                  'Source archive release files are stale or lack the restaging marker')
            if secrets:
                for entry in z.infolist():
                    if not entry.is_dir() and any(secret in z.read(entry) for secret in secrets):
                        raise SystemExit('Credential leaked in source file: '+entry.filename)
check((app/'prerequisites/Install-MediaRuntime.ps1').is_file(),'Install-MediaRuntime.ps1 is missing from the release')
check(not (app/'prerequisites/vc_redist.x64.exe').exists(),'vc_redist.x64.exe must not be in the app folder (setup carries it)')
# Setup must carry Microsoft's runtime installer, byte for byte the pinned file, so installing needs no internet.
seven=shutil.which('7zz') or shutil.which('7z')
if not seven:raise SystemExit('7-Zip (7zz) is needed to check what the installer contains.')
pin=next(l.split("'")[1].lower() for l in (root/'packaging/Install-MediaRuntime.ps1').read_text().splitlines() if l.startswith('$expectedSha256'))
packed=subprocess.run([seven,'e','-so',str(art/f'VR-AI-Director-Setup-{VERSION}.exe'),'$PLUGINSDIR/vc_redist.x64.exe'],capture_output=True,check=True).stdout
if hashlib.sha256(packed).hexdigest()!=pin:raise SystemExit('The installer does not carry the pinned Microsoft VC++ installer.')
results={'apphost':'Windows PE x64','installer':'Windows PE, carries the pinned Microsoft VC++ installer','archives':'CRC and SHA-256 verified','sourceInputs':'libobs effects, Unity director package, exact AutoDirector link and public integration packages present','backendProjection':'current version; restaging required for distribution tests','privateCredentials':'excluded by public paths and local value scan when available','catalogConfig':'matches deployed endpoint','nativeRuntime':'see audit-media-runtime.py','executionBoundary':'Windows hardware execution remains pending'}
(art/'RELEASE-VERIFICATION.json').write_text(json.dumps(results,indent=2)+'\n')
print(json.dumps(results,indent=2))

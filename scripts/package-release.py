#!/usr/bin/env python3
"""Package reviewed public artifacts and a source tree ready for isolated restaging.

The source ZIP cannot contain the final Developer Kit size: the Kit contains that ZIP.
Its backend JSON therefore names this release but requires a fresh staging pass before
backend distribution tests or deployment. Never copy previous release metadata into it.
"""
from pathlib import Path
import hashlib,json,os,re,zipfile
VERSION=re.search(r'<Version>(\d+\.\d+\.\d+)</Version>',(Path(__file__).resolve().parent.parent/'src/VRAIDetector.App/VRAIDetector.App.csproj').read_text()).group(1)  # the one place the version is set
ROOT=Path(__file__).resolve().parent.parent
ART=ROOT/'artifacts'; OUT=ART/'VR-AI-Director-win-x64'
zip_path=ART/'VR-AI-Director-win-x64.zip'
with zipfile.ZipFile(zip_path,'w',zipfile.ZIP_DEFLATED,compresslevel=6) as z:
    for p in sorted(OUT.rglob('*')):
        if p.is_file(): z.write(p,p.relative_to(ART))
source=ART/f'VR-AI-Director-Source-{VERSION}.zip'
allowed_dirs={'src','tests','plugins','backend','scripts','docs','packaging','licenses','tools','build-service'}
excluded={'bin','obj','node_modules','.wrangler','dist','dependencies','artifacts','.private','.tools','.git','.venv','venv','.cache','.pytest_cache','coverage','__pycache__','.DS_Store','TestResults'}
allowed_root={'VRAIDetector.slnx','Directory.Build.props','global.json','.gitignore','LICENSE','README.md','THIRD-PARTY-NOTICES.md','SOURCE-DEPENDENCIES.md'}
effects=ROOT/'runtime/media-runtime/data/libobs'
if not (effects/'default.effect').is_file() or not (effects/'color.effect').is_file():
    raise SystemExit('Missing pinned libobs effects. Run scripts/fetch-media-runtime.sh first.')
if not (ROOT/'build-service/unity-package/com.vraidirector.director/package.json').is_file():
    raise SystemExit('Missing Unity director package.')
installer=ART/f'VR-AI-Director-Setup-{VERSION}.exe'
builder=ART/'VR-AI-Director-GameBuilder-win-x64.zip'
if not installer.is_file() or not builder.is_file():
    raise SystemExit('Build the installer and Game Builder before packaging source metadata.')
link=ROOT/'build-service/AutoDirector-link/VRAIDirectorLink.cs'
if not link.is_file(): raise SystemExit('Missing public AutoDirector link source.')
with zipfile.ZipFile(builder) as built_builder:
    packaged_link='VR-AI-Director-GameBuilder-win-x64/AutoDirector-link/VRAIDirectorLink.cs'
    try: packaged_bytes=built_builder.read(packaged_link)
    except KeyError: raise SystemExit('Game Builder ZIP lacks the AutoDirector link.') from None
    if packaged_bytes!=link.read_bytes():
        raise SystemExit('Game Builder link differs from build-service/AutoDirector-link. Rebuild Game Builder.')
def sha256(path):
    h=hashlib.sha256()
    with path.open('rb') as f:
        for block in iter(lambda:f.read(4*1024*1024),b''): h.update(block)
    return h.hexdigest()
def projected_split(path,prefix):
    size=path.stat().st_size
    count=(size+20*1024*1024-1)//(20*1024*1024)
    return {'name':path.name,'size':size,'parts':[f'/release/{prefix}-{VERSION}.{i:03d}' for i in range(count)]}
release_projection={'version':VERSION,'downloadUrl':None,'sha256':None}
files_projection={
    'installer':installer.name,
    'developerKit':f'VR-AI-Director-DeveloperKit-{VERSION}.zip',
    'gameBuilder':builder.name,
    'split':[projected_split(installer,'setup'),projected_split(builder,'gamebuilder')],
    '_stagingRequired':'Run scripts/stage-website-release.py with this release artifacts before backend tests or deployment.',
}
overrides={
    Path('backend/release.json'):json.dumps(release_projection,indent=2)+'\n',
    Path('backend/src/release-files.json'):json.dumps(files_projection,indent=2)+'\n',
}
with zipfile.ZipFile(source,'w',zipfile.ZIP_DEFLATED,compresslevel=6) as z:
    for name in sorted(allowed_root):
        p=ROOT/name
        if p.is_file() and not p.is_symlink(): z.write(p,Path('VR-AI-Director-Source')/name)
    for directory in sorted(allowed_dirs):
        for current,subdirs,files in os.walk(ROOT/directory,followlinks=False):
            subdirs[:]=sorted(name for name in subdirs if name not in excluded
                              and not (Path(current)/name).is_symlink())
            for name in sorted(files):
                p=Path(current)/name
                rel=p.relative_to(ROOT)
                if name in excluded or not p.is_file() or p.is_symlink(): continue
                if name.startswith(('.env','.dev.vars')) or name in {'cloudflare-secrets.json','creator-credentials.txt'}:
                    raise SystemExit('Private file rejected: '+str(rel))
                if rel in overrides: continue
                z.write(p,Path('VR-AI-Director-Source')/rel)
    for rel,content in overrides.items():
        z.writestr(str(Path('VR-AI-Director-Source')/rel),content)
    for p in sorted(effects.glob('*.effect')):
        if p.is_file() and not p.is_symlink():
            z.write(p,Path('VR-AI-Director-Source/runtime/media-runtime/data/libobs')/p.name)
    for p in sorted((ROOT/'delivery-assets/integration').glob('*.zip')):
        if p.is_file() and not p.is_symlink():
            z.write(p,Path('VR-AI-Director-Source/delivery-assets/integration')/p.name)
dependency_root=ROOT/'runtime'/'corresponding-source'
if not (dependency_root/'MEDIA_SOURCE_MANIFEST.json').exists():
    # Archive names and manifest are produced by the verified media fetch script.
    if not any(dependency_root.glob('*.json')): raise SystemExit('Corresponding-source manifest missing')
dependencies=ART/f'VR-AI-Director-SourceDependencies-{VERSION}.zip'
with zipfile.ZipFile(dependencies,'w',zipfile.ZIP_STORED) as z:
    for p in sorted(dependency_root.rglob('*')):
        if p.is_file(): z.write(p,Path('corresponding-source')/p.relative_to(dependency_root))
files=[zip_path,source,dependencies,ART/f'VR-AI-Director-Setup-{VERSION}.exe']
lines=[]
for p in files:
    lines.append(f'{sha256(p)}  {p.name}')
    print(f'{p.name}: {p.stat().st_size/1024/1024:.1f} MiB')
(ART/'SHA256SUMS').write_text('\n'.join(lines)+'\n')
manifest={str(p.relative_to(OUT)):hashlib.sha256(p.read_bytes()).hexdigest() for p in sorted(OUT.rglob('*')) if p.is_file()}
(ART/'PACKAGE-FILE-HASHES.json').write_text(json.dumps(manifest,indent=2)+'\n')
print('Created release archives, source archive, package hashes and SHA256SUMS.')

#!/usr/bin/env python3
from pathlib import Path
import sys
root,target=map(Path,sys.argv[1:])
def esc(p):return str(p).replace('/','\\').replace('$','$$').replace('"','$\\"')
files=sorted(p.relative_to(root) for p in root.rglob('*') if p.is_file())
dirs=sorted((p.relative_to(root) for p in root.rglob('*') if p.is_dir()),key=lambda p:len(p.parts),reverse=True)
lines=['; Generated from this release only. Do not recursively remove unknown files.']
lines += [f'Delete "$INSTDIR\\{esc(p)}"' for p in files]
lines += [f'RMDir "$INSTDIR\\{esc(p)}"' for p in dirs]
target.write_text('\n'.join(lines)+'\n')

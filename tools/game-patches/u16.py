import re,sys
data=open(sys.argv[1],'rb').read()
pat=re.compile(sys.argv[2],re.I)
seen=set()
for m in re.finditer(rb'(?:[\x20-\x7e]\x00){4,}',data):
    s=m.group().decode('utf-16le')
    if pat.search(s) and s not in seen:
        seen.add(s); print(s[:200])

import sys, io, zipfile, urllib.request
class R(io.RawIOBase):
    def __init__(s,u):
        s.u=urllib.request.urlopen(urllib.request.Request(u,method='HEAD')).url
        s.n=int(urllib.request.urlopen(urllib.request.Request(s.u,method='HEAD')).headers['Content-Length']); s.p=0
    def seekable(s): return True
    def readable(s): return True
    def seek(s,o,w=0): s.p = o if w==0 else (s.p+o if w==1 else s.n+o); return s.p
    def tell(s): return s.p
    def read(s,k=-1):
        if k<0: k=s.n-s.p
        if k==0 or s.p>=s.n: return b''
        e=min(s.n,s.p+k)-1
        d=urllib.request.urlopen(urllib.request.Request(s.u,headers={'Range':f'bytes={s.p}-{e}'})).read()
        s.p+=len(d); return d
    def readinto(s,b):
        d=s.read(len(b)); b[:len(d)]=d; return len(d)
z=zipfile.ZipFile(io.BufferedReader(R(sys.argv[1]),1<<20))
if len(sys.argv)==2:
    for i in z.infolist(): print(i.file_size, i.filename)
else:
    for name in sys.argv[2:]:
        sys.stdout.buffer.write(z.read(name))

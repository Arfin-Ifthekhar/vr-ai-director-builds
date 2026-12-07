#!/usr/bin/env python3
"""Smoke test the deployed catalog without adding synthetic games or logging credentials."""
import json,pathlib,urllib.request,urllib.error
root=pathlib.Path(__file__).resolve().parent.parent
base=json.loads((root/'src/VRAIDetector.App/appsettings.json').read_text())['catalogUrl']
credential=(root/'.private/creator-credentials.txt').read_text().splitlines()
username=next(x.removeprefix('Username: ') for x in credential if x.startswith('Username: '))
password=next(x.removeprefix('Password: ') for x in credential if x.startswith('Password: '))
def request(path,method='GET',body=None,token=None):
    headers={'Content-Type':'application/json','Accept':'application/json','User-Agent':'VR-AI-Director/0.2'}
    if token:headers['Authorization']='Bearer '+token
    req=urllib.request.Request(base+path,data=None if body is None else json.dumps(body).encode(),headers=headers,method=method)
    try:
        with urllib.request.urlopen(req,timeout=30) as r:return r.status,json.loads(r.read() or b'null')
    except urllib.error.HTTPError as e:
        raw=e.read()
        try:return e.code,json.loads(raw or b'null')
        except json.JSONDecodeError:return e.code,{'error':'Non-JSON HTTP error'}
results=[]
for path in ['/health','/v1/catalog']:
    status,data=request(path);assert status==200,(path,status);results.append({'path':path,'status':status})
    if path.endswith('catalog'):results[-1]['gameCount']=len(data['games'])
status,_=request('/v1/creator/games','POST',{});assert status==401,status
results.append({'check':'anonymous add rejected','status':status})
status,data=request('/v1/creator/login','POST',{'username':username,'password':password});assert status==200,status
token=data['token'];results.append({'check':'creator sign-in','status':status})
try:
    status,_=request('/v1/creator/games','POST',{},token);assert status==400,status
    results.append({'check':'invalid manifest rejected','status':status})
finally:
    status,_=request('/v1/creator/logout','POST',token=token);assert status==204,status
    results.append({'check':'creator logout','status':status})
status,_=request('/v1/creator/games','POST',{},token);assert status==401,status
results.append({'check':'revoked session rejected','status':status})
(root/'artifacts').mkdir(exist_ok=True)
(root/'artifacts/backend-smoke.json').write_text(json.dumps({'baseUrl':base,'results':results},indent=2)+'\n')
print(json.dumps(results,indent=2))

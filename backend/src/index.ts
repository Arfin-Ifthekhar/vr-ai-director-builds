import { parseManifest } from './manifest';
import { appRelease } from './release';
import { renderSite, releaseFiles } from './site';
import { download } from './downloads';
import { AccountError, accountRoute, privacyPage, type AccountEnv } from './accounts';
import { BuildError, listBuilds, publishBuild, reportStatus, requireBuilder, setCompatibility, startBuild, type BuildEnv } from './builds';
export interface Env extends BuildEnv, AccountEnv { DB: D1Database; RELEASES?: R2Bucket; ASSETS?: Fetcher; CREATOR_USERNAME: string; CREATOR_PASSWORD_HASH: string; AUTH_PEPPER: string }
const enc = new TextEncoder();
const SESSION_SECONDS = 2 * 60 * 60;
function json(data: unknown, status = 200, headers: Record<string,string> = {}): Response {
  return new Response(JSON.stringify(data), { status, headers: { 'Content-Type':'application/json; charset=utf-8','Cache-Control':'no-store','X-Content-Type-Options':'nosniff','Referrer-Policy':'no-referrer', ...headers } });
}
function html(body: string, maxAge = 60): Response {
  return new Response(body,{headers:{'Content-Type':'text/html; charset=utf-8','Cache-Control':`public, max-age=${maxAge}`,'X-Content-Type-Options':'nosniff','Referrer-Policy':'no-referrer','Content-Security-Policy':"default-src 'none'; style-src 'unsafe-inline'; img-src 'self' data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'"}});
}
function hex(a: ArrayBuffer): string { return [...new Uint8Array(a)].map(x=>x.toString(16).padStart(2,'0')).join(''); }
async function digest(value: string): Promise<string> { return hex(await crypto.subtle.digest('SHA-256',enc.encode(value))); }
async function hmac(env: Env, value: string): Promise<string> {
  const key=await crypto.subtle.importKey('raw',enc.encode(env.AUTH_PEPPER),{name:'HMAC',hash:'SHA-256'},false,['sign']);
  return hex(await crypto.subtle.sign('HMAC',key,enc.encode(value)));
}
function equal(a: string,b: string): boolean { let result=a.length ^ b.length; for(let i=0;i<64;i++)result|=(a.charCodeAt(i)||0)^(b.charCodeAt(i)||0);return result===0; }
// Developer passwords chosen by a person: PBKDF2-SHA256 (100,000 iterations, the Workers maximum), per-password salt,
// then HMAC with the server-only pepper. Format: pbkdf2-sha256$<iterations>$<salt base64url>$<hex>.
// The older 64-hex HMAC verifier (machine-generated random password) is still accepted.
const PBKDF2_HASH=/^pbkdf2-sha256\$(\d{5,6})\$([A-Za-z0-9_-]{22,64})\$([a-f0-9]{64})$/;
function ready(env: Env): boolean { return !!env.CREATOR_USERNAME && (/^[a-f0-9]{64}$/i.test(env.CREATOR_PASSWORD_HASH||'') || PBKDF2_HASH.test(env.CREATOR_PASSWORD_HASH||'')) && (env.AUTH_PEPPER?.length||0)>=43; }
function base64url(value: string): Uint8Array { const text=atob(value.replaceAll('-','+').replaceAll('_','/')+'='.repeat((4-value.length%4)%4)); return Uint8Array.from(text,c=>c.charCodeAt(0)); }
function normalizeUsername(value: string): string { return value.trim().toLowerCase(); }
async function passwordMatches(env: Env, username: string, password: string): Promise<boolean> {
  const stored=env.CREATOR_PASSWORD_HASH;
  const pbkdf2=PBKDF2_HASH.exec(stored);
  let candidate: string, expected: string;
  if(pbkdf2){
    const iterations=Number(pbkdf2[1]);
    if(iterations<50000||iterations>100000)return false;
    const key=await crypto.subtle.importKey('raw',enc.encode(password),'PBKDF2',false,['deriveBits']);
    const derived=await crypto.subtle.deriveBits({name:'PBKDF2',hash:'SHA-256',salt:base64url(pbkdf2[2]),iterations},key,256);
    const pepper=await crypto.subtle.importKey('raw',enc.encode(env.AUTH_PEPPER),{name:'HMAC',hash:'SHA-256'},false,['sign']);
    candidate=hex(await crypto.subtle.sign('HMAC',pepper,derived)); expected=pbkdf2[3];
  } else {
    // ready() accepts the legacy hex verifier in either case; hmac() produces lowercase.
    candidate=await hmac(env,`creator-password\0${username}\0${password}`); expected=stored.toLowerCase();
  }
  const sameUser=equal(await digest(normalizeUsername(username)),await digest(normalizeUsername(env.CREATOR_USERNAME)));
  return equal(candidate,expected) && sameUser;
}
async function publishedRelease(env: Env) {
  if (!appRelease.downloadUrl || (!env.ASSETS && (!env.RELEASES || !await env.RELEASES.head(releaseFiles[0]))))
    return { ...appRelease, downloadUrl: null, sha256: null };
  return appRelease;
}
async function body(request: Request): Promise<unknown> {
  if ((request.headers.get('content-type')||'').split(';')[0].trim().toLowerCase() !== 'application/json') throw new HttpError(415,'Use application/json.');
  if (Number(request.headers.get('content-length')||0)>32768) throw new HttpError(413,'Request exceeds 32 KiB.');
  if(!request.body)throw new HttpError(400,'Request body is required.');
  const reader=request.body.getReader();const chunks:Uint8Array[]=[];let length=0;
  for(;;){const {done,value}=await reader.read();if(done)break;length+=value.byteLength;if(length>32768){await reader.cancel();throw new HttpError(413,'Request exceeds 32 KiB.');}chunks.push(value);}
  const all=new Uint8Array(length);let offset=0;for(const chunk of chunks){all.set(chunk,offset);offset+=chunk.length;}
  try{return JSON.parse(new TextDecoder('utf-8',{fatal:true,ignoreBOM:true}).decode(all));}catch{throw new HttpError(400,'Invalid JSON body.');}
}
class HttpError extends Error { constructor(public status:number,message:string){super(message);} }
/** The address a login attempt is counted against. One IPv6 /64 is one network (it holds unlimited addresses), so
 * IPv6 is counted per /64; IPv4 per address. */
export function loginNetwork(ip:string):string{
  if(!ip.includes(':'))return ip;
  const [head,tail='']=ip.toLowerCase().split('::');
  const left=head?head.split(':'):[], right=tail?tail.split(':'):[];
  const groups=[...left,...Array(Math.max(0,8-left.length-right.length)).fill('0'),...right];
  return groups.slice(0,4).map(g=>g.replace(/^0+(?=.)/,'')).join(':')+'::/64';
}
async function limitLogin(request:Request,env:Env,now:number):Promise<void>{
  const ip=loginNetwork(request.headers.get('CF-Connecting-IP')||'local');
  const window=Math.floor(now/900); const bucket=await hmac(env,`login-ip\0${ip}\0${window}`);
  const row=await env.DB.prepare('INSERT INTO auth_attempts(bucket,count,expires_at) VALUES(?,1,?) ON CONFLICT(bucket) DO UPDATE SET count=count+1 RETURNING count').bind(bucket,(window+1)*900).first<{count:number}>();
  if(!row||row.count>5)throw new HttpError(429,'Too many sign-in attempts. Try again in 15 minutes.');
  // A chosen password is guessable, so failed attempts are also capped across all networks (a distributed guessing
  // attack). Only failures count: the developer's own successful sign-ins never use up this budget.
  const global=await env.DB.prepare('SELECT count FROM auth_attempts WHERE bucket=? AND expires_at>?').bind(await hmac(env,`login-global-failed\0${window}`),now).first<{count:number}>();
  if(global&&global.count>=100)throw new HttpError(429,'Too many sign-in attempts. Try again in 15 minutes.');
}
async function recordFailedLogin(env:Env,now:number):Promise<void>{
  const window=Math.floor(now/900);
  await env.DB.prepare('INSERT INTO auth_attempts(bucket,count,expires_at) VALUES(?,1,?) ON CONFLICT(bucket) DO UPDATE SET count=count+1').bind(await hmac(env,`login-global-failed\0${window}`),(window+1)*900).run();
}
async function authenticated(request:Request,env:Env,now:number):Promise<string>{
  const authorization=request.headers.get('Authorization')||'';
  if(!/^Bearer [A-Za-z0-9_-]{43}$/.test(authorization))throw new HttpError(401,'Developer login required.');
  const tokenHash=await digest(authorization.slice(7));
  const row=await env.DB.prepare('SELECT expires_at FROM creator_sessions WHERE token_hash=?').bind(tokenHash).first<{expires_at:number}>();
  if(!row||row.expires_at<=now)throw new HttpError(401,'Developer session expired.');
  return tokenHash;
}
export default {
  async fetch(request:Request,env:Env,ctx?:ExecutionContext):Promise<Response>{
    const now=Math.floor(Date.now()/1000),path=new URL(request.url).pathname;
    try {
      if(path==='/'&&request.method==='HEAD')return new Response(null,{status:200,headers:html(renderSite(await publishedRelease(env))).headers});
      if(path==='/'&&request.method==='GET')return html(renderSite(await publishedRelease(env)));
      if(path.startsWith('/downloads/'))return await download(request,env.RELEASES,env.ASSETS,ctx?ctx.waitUntil.bind(ctx):undefined);
      if(path==='/privacy'&&request.method==='GET')return html(privacyPage(),300);
      const account=await accountRoute(request,env,now,path,body);
      if(account)return account;
      if(path==='/health'&&request.method==='GET')return json({service:'VR AI Director catalog',schemaVersion:1});
      if(path==='/v1/app-release'&&request.method==='GET')return json(await publishedRelease(env));
      if(path==='/v1/catalog'&&request.method==='GET'){
        const rows=await env.DB.prepare('SELECT manifest FROM games ORDER BY created_at,id LIMIT 1000').all<{manifest:string}>();
        // App versions before 0.3.0 reject the whole catalog when they meet a Steam entry, so only apps that ask get them.
        const steam=(new URL(request.url).searchParams.get('features')??'').split(',').includes('steam');
        return json({games:rows.results.map(r=>JSON.parse(r.manifest) as {integration?:string}).filter(g=>steam||g.integration!=='steam')});
      }
      if(path==='/v1/creator/login'&&request.method==='POST'){
        if(!ready(env))throw new HttpError(503,'Developer access has not been configured.');
        await limitLogin(request,env,now);
        const value=await body(request) as Record<string,unknown>;
        if(!value||typeof value.username!=='string'||typeof value.password!=='string'||value.username.length>120||value.password.length>512)throw new HttpError(400,'Enter a username and password.');
        if(!await passwordMatches(env,value.username,value.password)){await recordFailedLogin(env,now);throw new HttpError(401,'Developer login failed.');}
        const token=btoa(String.fromCharCode(...crypto.getRandomValues(new Uint8Array(32)))).replaceAll('+','-').replaceAll('/','_').replaceAll('=','');
        const expires=now+SESSION_SECONDS;
        await env.DB.prepare('INSERT INTO creator_sessions(token_hash,expires_at) VALUES(?,?)').bind(await digest(token),expires).run();
        return json({token,expiresAt:new Date(expires*1000).toISOString()});
      }
      if(path==='/v1/creator/logout'&&request.method==='POST'){
        const tokenHash=await authenticated(request,env,now);
        await env.DB.prepare('DELETE FROM creator_sessions WHERE token_hash=?').bind(tokenHash).run();
        return new Response(null,{status:204,headers:{'Cache-Control':'no-store'}});
      }
      if(path==='/v1/creator/games'&&request.method==='POST'){
        await authenticated(request,env,now);
        let game;try{game=parseManifest(await body(request));}catch(error){if(error instanceof HttpError)throw error;throw new HttpError(400,(error as Error).message);}
        // A newer Game Builder build of a built-in game replaces the old one and starts Unverified again.
        if(game.integration==='built-in'){
          const existing=await env.DB.prepare('SELECT manifest FROM games WHERE id=?').bind(game.id).first<{manifest:string}>();
          if(existing){
            if((JSON.parse(existing.manifest) as {integration?:string}).integration!=='built-in')throw new HttpError(409,'A game with this ID was added with the plugin loader and is not replaced by a build.');
            await env.DB.prepare('UPDATE games SET manifest=? WHERE id=?').bind(JSON.stringify({...game,compatibility:'unverified'}),game.id).run();
            return json({id:game.id,replaced:true},200);
          }
        }
        const result=await env.DB.prepare('INSERT INTO games(id,manifest,created_at) SELECT ?,?,? WHERE (SELECT COUNT(*) FROM games)<1000 ON CONFLICT(id) DO NOTHING').bind(game.id,JSON.stringify(game),now).run();
        if(result.meta.changes===0)throw new HttpError(409,'Game ID already exists or the 1,000-game catalog limit was reached.');
        return json({id:game.id},201);
      }
      if(path==='/v1/creator/builds'&&request.method==='POST'){
        await authenticated(request,env,now);
        return json(await startBuild(env,await body(request) as Record<string,unknown>,now),202);
      }
      if(path==='/v1/creator/builds'&&request.method==='GET'){
        await authenticated(request,env,now);
        return json(await listBuilds(env));
      }
      const compatibilityRoute=/^\/v1\/creator\/games\/([a-z0-9][a-z0-9-]{0,79})\/compatibility$/.exec(path);
      if(compatibilityRoute&&request.method==='POST'){
        await authenticated(request,env,now);
        return json(await setCompatibility(env,compatibilityRoute[1],await body(request) as Record<string,unknown>));
      }
      const statusRoute=/^\/v1\/builder\/builds\/([A-Za-z0-9_-]{16,64})\/status$/.exec(path);
      if(statusRoute&&request.method==='POST'){
        await requireBuilder(env,request);
        await reportStatus(env,statusRoute[1],await body(request) as Record<string,unknown>,now);
        return new Response(null,{status:204,headers:{'Cache-Control':'no-store'}});
      }
      if(path==='/v1/builder/games'&&request.method==='POST'){
        await requireBuilder(env,request);
        return json(await publishBuild(env,await body(request) as Record<string,unknown>,now),201);
      }
      return json({error:'Route not found.'},404);
    } catch(error){
      if(error instanceof HttpError)return json({error:error.message},error.status,error.status===429?{'Retry-After':'900'}:{});
      if(error instanceof BuildError)return json({error:error.message},error.status);
      if(error instanceof AccountError)return json({error:error.message},error.status,error.status===429?{'Retry-After':'900'}:{});
      // Do not expose SQL, tokens, runtime internals or credentials to the client/logs.
      return json({error:'Catalog service is temporarily unavailable.'},503);
    }
  },
  async scheduled(_event:ScheduledController,env:Env):Promise<void>{
    const now=Math.floor(Date.now()/1000);
    await env.DB.batch([env.DB.prepare('DELETE FROM creator_sessions WHERE expires_at<=?').bind(now),env.DB.prepare('DELETE FROM auth_attempts WHERE expires_at<=?').bind(now),env.DB.prepare('DELETE FROM user_sessions WHERE expires_at<=?').bind(now)]);
  }
} satisfies ExportedHandler<Env>;

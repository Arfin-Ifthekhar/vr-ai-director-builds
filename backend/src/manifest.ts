export type PackageAsset = { url: string; sha256: string; destination: string; maximumBytes: number };
export type GameManifest = {
  schemaVersion: 1; id: string; title: string; description: string; version: string;
  engine: 'unity-mono' | 'unity-il2cpp'; coverUrl: string; websiteUrl: string;
  gameArchive: PackageAsset; executablePath: string; executableSha256: string;
  adapterId: string; integrationPackages: PackageAsset[];
  // 'bepinex': loader + plugin packages are added to an existing build. 'built-in': the build service
  // compiled the director into the game, so no packages are needed and IL2CPP is acceptable.
  // 'steam': the player's own Steam install gets the loader + plugin; nothing of the game is hosted.
  integration: 'bepinex' | 'built-in' | 'steam';
  steamAppId: string;
  compatibility: 'unverified' | 'supported' | 'unsupported'; compatibilityNotes: string;
};
const id = /^[a-z0-9][a-z0-9-]{0,79}$/;
const hash = /^[a-fA-F0-9]{64}$/;
const device = /^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(?:\..*)?$/i;
export function safePath(value: unknown, empty = false): value is string {
  if (typeof value !== 'string') return false;
  if (value === '') return empty;
  return value.length <= 240 && !/[\x00-\x1f\x7f:*?"<>|]/.test(value) &&
    value.replaceAll('\\', '/').split('/').every(p => p !== '' && p !== '.' && p !== '..' && !/[. ]$/.test(p) && !device.test(p));
}
export function publicHttps(value: unknown): value is string {
  if (typeof value !== 'string' || value.length > 2048) return false;
  try {
    const u = new URL(value), host = u.hostname.toLowerCase().replace(/\.+$/, '');
    if (u.protocol !== 'https:' || u.username || u.password || u.hash || (u.port && u.port !== '443') || !host.includes('.') || host.endsWith('.local') || host.endsWith('.localhost')) return false;
    if (host.includes(':')) return false;
    if (/^\d+\.\d+\.\d+\.\d+$/.test(host)) {
      const [a,b] = host.split('.').map(Number);
      if ([0,10,127].includes(a) || a >= 224 || a === 169 && b === 254 || a === 172 && b >= 16 && b <= 31 || a === 192 && b === 168 || a === 100 && b >= 64 && b <= 127) return false;
    }
    return true;
  } catch { return false; }
}
function object(x: unknown): x is Record<string, unknown> { return x !== null && typeof x === 'object' && !Array.isArray(x); }
function string(x: unknown, max: number, required = false): x is string { return typeof x === 'string' && x.length <= max && (!required || x.trim().length > 0); }
function packageAsset(x: unknown, original: boolean): x is PackageAsset {
  return object(x) && publicHttps(x.url) && typeof x.sha256 === 'string' && hash.test(x.sha256) &&
    Number.isSafeInteger(x.maximumBytes) && (x.maximumBytes as number) > 0 && (x.maximumBytes as number) <= 8 * 1024 ** 3 && safePath(x.destination, true) && (!original || x.destination === '');
}
const steamAppId = /^[1-9][0-9]{0,9}$/;
// Steam games are never hosted: no archive and no fixed executable fingerprint (Steam updates them).
function steamArchive(x: unknown): boolean {
  return object(x) && x.url === '' && x.sha256 === '' && x.destination === '' && x.maximumBytes === 0;
}
export function parseManifest(x: unknown): GameManifest {
  const steam = object(x) && x.integration === 'steam';
  if (steam && (typeof x.steamAppId !== 'string' || !steamAppId.test(x.steamAppId) || x.engine !== 'unity-mono' || !steamArchive(x.gameArchive) ||
    x.executableSha256 !== '' || x.executablePath !== '' && !safePath(x.executablePath) || !Array.isArray(x.integrationPackages) || x.integrationPackages.length === 0))
    throw new Error('Invalid Steam game entry. It needs a Steam app ID, a Unity Mono runtime, no hosted archive and the director packages.');
  if (!steam && object(x) && x.steamAppId !== undefined && x.steamAppId !== '') throw new Error('Only Steam game entries have a Steam app ID.');
  if (!object(x) || x.schemaVersion !== 1 || typeof x.id !== 'string' || !id.test(x.id) ||
    !string(x.title,120,true) || !string(x.description,4000) || !string(x.version,80,true) || !/^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$/.test(x.version) || /\.$/.test(x.version) || device.test(x.version) ||
    !['unity-mono','unity-il2cpp'].includes(x.engine as string) || !string(x.coverUrl,2048) || x.coverUrl !== '' && !publicHttps(x.coverUrl) ||
    !string(x.websiteUrl,2048) || x.websiteUrl !== '' && !publicHttps(x.websiteUrl) || !(steam || packageAsset(x.gameArchive,true)) ||
    !(steam && x.executablePath === '') && (!safePath(x.executablePath) || !x.executablePath.toLowerCase().endsWith('.exe')) ||
    typeof x.executableSha256 !== 'string' || !steam && !hash.test(x.executableSha256) ||
    !string(x.adapterId,80) || !Array.isArray(x.integrationPackages) || x.integrationPackages.length > 8 || !x.integrationPackages.every(p=>packageAsset(p,false)) ||
    !['unverified','supported','unsupported'].includes(x.compatibility as string) || !string(x.compatibilityNotes,2000) ||
    x.integration !== undefined && x.integration !== 'bepinex' && x.integration !== 'built-in' && x.integration !== 'steam' ||
    x.compatibility === 'supported' && (!id.test(x.adapterId) || x.adapterId === 'generic' ||
      (x.integration !== 'built-in' && (x.engine !== 'unity-mono' || x.integrationPackages.length === 0)))) throw new Error('Invalid game manifest. Check URLs, hashes, paths and integration metadata.');
  // Keep only the signed-off schema; no arbitrary scripts or extra server fields.
  const p = (v: PackageAsset): PackageAsset => ({url:v.url, sha256:v.sha256.toLowerCase(), destination:v.destination, maximumBytes:v.maximumBytes});
  const archive = x.gameArchive as PackageAsset;
  return {schemaVersion:1,id:x.id,title:x.title,description:x.description,version:x.version,engine:x.engine as GameManifest['engine'],coverUrl:x.coverUrl,websiteUrl:x.websiteUrl,
    gameArchive:steam ? {url:'',sha256:'',destination:'',maximumBytes:0} : p(archive),executablePath:x.executablePath,executableSha256:x.executableSha256.toLowerCase(),adapterId:x.adapterId,
    integrationPackages:x.integrationPackages.map(p),integration:(x.integration ?? 'bepinex') as GameManifest['integration'],steamAppId:steam ? x.steamAppId as string : '',
    compatibility:x.compatibility as GameManifest['compatibility'],compatibilityNotes:x.compatibilityNotes};
}

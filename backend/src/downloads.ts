import { releaseFiles, unlistedFiles } from './site';
import files from './release-files.json';

// Director plugin packages that Steam game entries in the catalog download (pinned by SHA-256 in each manifest).
export const integrationFiles: Record<string, string> = {
  'vraidetector-director-plugin-1.1.0.zip': '/integration/vraidetector-director-plugin-1.1.0.zip',
  'vraidetector-director-plugin-1.2.0.zip': '/integration/vraidetector-director-plugin-1.2.0.zip',
};
const allowed = new Set<string>([...releaseFiles, ...unlistedFiles, ...Object.keys(integrationFiles)]);
// Files larger than the 25 MiB static-asset limit are stored in parts and joined while streaming.
const splitFiles = new Map(files.split.map(entry => [entry.name, entry]));
// Small release files served as one static asset each (download name → asset path).
const staticSingles: Record<string, string> = { SHA256SUMS: '/SHA256SUMS', ...integrationFiles };

type AssetBinding = Pick<Fetcher, 'fetch'>;

function headers(file: string, object: R2Object): Headers {
  return new Headers({
    'Accept-Ranges': 'bytes',
    'Cache-Control': 'public, max-age=300',
    'Content-Disposition': `attachment; filename="${file}"`,
    'Content-Type': file === 'SHA256SUMS' ? 'text/plain; charset=utf-8' : 'application/octet-stream',
    'ETag': object.httpEtag,
    'Last-Modified': object.uploaded.toUTCString(),
    'X-Content-Type-Options': 'nosniff',
    'Referrer-Policy': 'no-referrer',
  });
}

type ByteRange = { offset: number; length: number };
function range(value: string, size: number): ByteRange | null {
  if (value.length > 128) return null;
  const match = /^bytes=(\d*)-(\d*)$/.exec(value);
  if (!match || (!match[1] && !match[2]) || size === 0) return null;
  if (!match[1]) {
    const suffix = Number(match[2]);
    if (!Number.isSafeInteger(suffix) || suffix <= 0) return null;
    return { offset: Math.max(0, size - suffix), length: Math.min(size, suffix) };
  }
  const start = Number(match[1]);
  const end = match[2] ? Number(match[2]) : size - 1;
  if (!Number.isSafeInteger(start) || !Number.isSafeInteger(end) || start >= size || end < start) return null;
  return { offset: start, length: Math.min(end, size - 1) - start + 1 };
}

function staticHeaders(file: string): Headers {
  return new Headers({
    'Cache-Control': 'public, max-age=300',
    'Content-Disposition': `attachment; filename="${file}"`,
    'Content-Type': file === 'SHA256SUMS' ? 'text/plain; charset=utf-8' : file.endsWith('.zip') ? 'application/zip' : 'application/octet-stream',
    'X-Content-Type-Options': 'nosniff',
    'Referrer-Policy': 'no-referrer',
  });
}

async function staticAsset(assets: AssetBinding, path: string, method: 'GET' | 'HEAD'): Promise<Response> {
  return assets.fetch(new Request(`https://assets.local${path}`, { method }));
}

async function staticDownload(request: Request, assets: AssetBinding, file: string, waitUntil?: (promise: Promise<unknown>) => void): Promise<Response> {
  if (Object.hasOwn(staticSingles, file)) {
    const response = await staticAsset(assets, staticSingles[file], request.method as 'GET' | 'HEAD');
    return response.ok ? new Response(response.body, { status: response.status, headers: staticHeaders(file) }) : new Response('File not found.', { status: 404, headers: { 'Cache-Control': 'no-store' } });
  }
  const split = splitFiles.get(file);
  if (!split) return new Response('File not found.', { status: 404, headers: { 'Cache-Control': 'no-store' } });
  const staticParts = split.parts;
  // Joined files can't be served in ranges. A Range header is ignored (allowed by RFC 9110): the full file is sent
  // with 200 and Accept-Ranges: none, so resuming downloaders simply start again instead of failing.
  const headers = staticHeaders(file);
  headers.set('Accept-Ranges', 'none');
  headers.set('Content-Length', String(split.size));
  if (request.method === 'HEAD') return new Response(null, { status: 200, headers });
  // Join the parts with native pipeTo: the runtime moves the bytes, so large files do not spend
  // Worker CPU time per chunk (a JavaScript copy loop hit the CPU limit and cut downloads short).
  // A failed part aborts the stream, so the client sees an error instead of a short "complete" file.
  const pipe = typeof FixedLengthStream === 'function' ? new FixedLengthStream(split.size) : new TransformStream<Uint8Array, Uint8Array>();
  const body = pipe.readable;
  const pump = (async () => {
    try {
      for (const part of staticParts) {
        const response = await staticAsset(assets, part, 'GET');
        if (!response.ok || !response.body) throw new Error('A release part is unavailable.');
        await response.body.pipeTo(pipe.writable, { preventClose: true });
      }
      await pipe.writable.close();
    } catch (error) {
      await pipe.writable.abort(error).catch(() => {});
    }
  })();
  waitUntil?.(pump);
  return new Response(body, { status: 200, headers });
}

export async function download(request: Request, bucket: R2Bucket | undefined, assets?: AssetBinding, waitUntil?: (promise: Promise<unknown>) => void): Promise<Response> {
  const url = new URL(request.url);
  const file = url.pathname.slice('/downloads/'.length);
  if (url.search || !allowed.has(file)) return new Response('File not found.', { status: 404, headers: { 'Cache-Control': 'no-store' } });
  if (request.method !== 'GET' && request.method !== 'HEAD') return new Response('Method not allowed.', { status: 405, headers: { Allow: 'GET, HEAD' } });
  if (assets) return staticDownload(request, assets, file, waitUntil);
  if (!bucket) return new Response('Downloads are temporarily unavailable.', { status: 503, headers: { 'Cache-Control': 'no-store' } });
  const metadata = await bucket.head(file);
  if (!metadata) return new Response('File not found.', { status: 404, headers: { 'Cache-Control': 'no-store' } });
  const responseHeaders = headers(file, metadata);
  const ifNoneMatch = request.headers.get('if-none-match');
  if (ifNoneMatch?.split(',').some(tag => tag.trim() === metadata.httpEtag || tag.trim() === '*'))
    return new Response(null, { status: 304, headers: responseHeaders });
  if (request.method === 'HEAD') {
    responseHeaders.set('Content-Length', String(metadata.size));
    return new Response(null, { status: 200, headers: responseHeaders });
  }
  const requestedRange = request.headers.get('range');
  const useRange = requestedRange && (!request.headers.has('if-range') || request.headers.get('if-range') === metadata.httpEtag);
  const selected = useRange ? range(requestedRange, metadata.size) : undefined;
  if (useRange && !selected) {
    responseHeaders.set('Content-Range', `bytes */${metadata.size}`);
    return new Response(null, { status: 416, headers: responseHeaders });
  }
  const object = await bucket.get(file, { onlyIf: { etagMatches: metadata.etag }, ...(selected ? { range: selected } : {}) });
  if (!object) return new Response('File not found.', { status: 404, headers: { 'Cache-Control': 'no-store' } });
  if (!('body' in object)) return new Response('File changed during download. Retry.', { status: 503, headers: { 'Cache-Control': 'no-store' } });
  responseHeaders.set('ETag', object.httpEtag);
  if (selected) {
    responseHeaders.set('Content-Range', `bytes ${selected.offset}-${selected.offset + selected.length - 1}/${metadata.size}`);
    responseHeaders.set('Content-Length', String(selected.length));
  } else responseHeaders.set('Content-Length', String(object.size));
  return new Response(object.body, { status: selected ? 206 : 200, headers: responseHeaders });
}

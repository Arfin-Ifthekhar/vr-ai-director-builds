import metadata from '../release.json';
import { publicHttps } from './manifest';

export type AppRelease = { version: string; downloadUrl: string | null; sha256: string | null };

export function parseRelease(value: unknown): AppRelease {
  if (value === null || typeof value !== 'object' || Array.isArray(value)) throw new Error('Invalid release metadata.');
  const release = value as Record<string, unknown>;
  if (Object.keys(release).length !== 3 ||
      typeof release.version !== 'string' || !/^(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)\.(?:0|[1-9]\d*)$/.test(release.version) ||
      release.version.length > 64 || release.version.split('.').some(part => !Number.isSafeInteger(Number(part)) || Number(part) > 2_147_483_647) ||
      ((release.downloadUrl === null) !== (release.sha256 === null)) ||
      (release.downloadUrl !== null && (!publicHttps(release.downloadUrl) || typeof release.sha256 !== 'string' || !/^[0-9a-fA-F]{64}$/.test(release.sha256))))
    throw new Error('Invalid release metadata.');
  return {version: release.version, downloadUrl: release.downloadUrl as string | null, sha256: (release.sha256 as string | null)?.toLowerCase() ?? null};
}

export const appRelease = parseRelease(metadata);

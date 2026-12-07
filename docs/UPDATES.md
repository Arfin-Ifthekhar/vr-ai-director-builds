# App update checks

The Settings **Check for updates** action makes one HTTPS `GET /v1/app-release` request to the public update service. The URL is fixed at app startup from packaged `appsettings.json` (`updateBaseUrl`, or its packaged `catalogUrl` when `updateBaseUrl` is absent). If that file is unavailable, AppBootstrap uses the project's public Worker URL. Changes to the user's catalog URL in Settings do not change the update destination.

The Worker serves the checked-in `backend/release.json` without authentication. There is no public route to change release metadata. Before a public installer is uploaded, its payload is:

```json
{"version":"0.1.1","downloadUrl":null,"sha256":null}
```

The desktop service compares three numeric version components with the installed app version. It accepts at most 8 KiB of JSON with exactly `version`, `downloadUrl`, and `sha256`; the latter two must both be null or both be present. A download URL must be public HTTPS without credentials, fragments, private hosts, or a nonstandard port, and the checksum must be 64 hexadecimal characters. A 15-second deadline covers both connection and response body reads. HTTP redirects, invalid metadata, and unreachable service responses produce clear errors. An offline check never reports that the app is up to date.

When the installer is absent, a current 0.1.1 app can truthfully report that it is up to date. To publish a future version, first host the Windows installer at a public HTTPS URL, compute its actual SHA-256, then update all three fields in `backend/release.json`, run the backend tests, and deploy the Worker. The UI may open the validated URL in the user's browser. The app does not download, execute, or automatically install updates, and this metadata check does not itself verify downloaded installer bytes.

## Distribution website and release files

The same Worker serves `/` as a light themed release page. It labels the program preview as an illustration and calls 0.1.1 an unsigned Windows testing build. It does not present the 720p/30 fps program output, ≤500 ms local latency target, GPU support, or Karting integration as Windows headset test results. The primary download link appears only when `release.json` contains a paired installer URL/checksum **and** the installer object exists in the bound release bucket. With no release bucket, the site stays online and the download control stays unavailable.

The planned read-only bucket binding is `RELEASES` for bucket `vr-ai-detector-releases`. Cloudflare R2 must be activated and the bucket created before adding this binding to `backend/wrangler.jsonc`:

```json
"r2_buckets": [{ "binding": "RELEASES", "bucket_name": "vr-ai-detector-releases" }]
```

Upload these five verified build outputs at the bucket root under their exact names, then set `backend/release.json` to the public same-origin URL `https://download.vr-ai-director.workers.dev/downloads/VR-AI-Detector-Setup-0.1.1.exe` and its actual installer SHA-256:

- `VR-AI-Detector-Setup-0.1.1.exe`
- `VR-AI-Detector-win-x64.zip`
- `VR-AI-Detector-Source-0.1.1.zip`
- `VR-AI-Detector-SourceDependencies-0.1.1.zip`
- `SHA256SUMS`

The Worker accepts only `GET` and `HEAD` for those exact `/downloads/` names. It streams objects from R2 without loading them into Worker memory, supports a single byte range, and returns ETag and explicit download content types. Missing files return uncached 404 responses. There are no public upload, delete, list, or arbitrary-key routes. The backend tests use a local Miniflare R2 bucket and must pass after publication metadata is updated. R2 activation and release upload are deployment prerequisites; neither is performed by the source build.

## Publishing a release (current method: static assets)

The live site serves downloads from Worker static assets in `delivery-assets/` (Cloudflare's per-file limit is 25 MiB). R2 is not used.

1. `scripts/build-release.sh` (with `LANG=en_US.UTF-8`).
2. `python3 scripts/stage-website-release.py <version>`. It verifies that the source ZIP has the current version's unstaged backend projection, creates the Developer Kit, splits the installer, kit and Game Builder into 20 MiB parts under `delivery-assets/release/`, checks that the parts rejoin to their published SHA-256 values, and writes final `backend/src/release-files.json` and `backend/release.json`.
3. `cd backend && npm test` (Node 22). `tests/static-release.test.ts` downloads the **freshly staged** installer and kit through the Worker code and compares their size and SHA-256 with `delivery-assets/SHA256SUMS`. Do not substitute a prior release's `delivery-assets` or metadata.
4. After reviewing the staged artifacts and completing the release approval, `npx wrangler deploy`. The homepage and `/v1/app-release` then offer the new version. Older installs see it with **Check for updates**.

The source ZIP deliberately contains `backend/release.json` with this build's version and no download link, plus `backend/src/release-files.json` with this build's installer and Game Builder projections and an `_stagingRequired` marker. It cannot contain the final Developer Kit size: the Kit contains that source ZIP. `stage-website-release.py` writes the exact size and parts only after the Kit is built. The backend distribution tests therefore require the staging step; running them against the source ZIP alone or an old `delivery-assets` folder is not a release verification.

To reproduce the packaged release from an extracted Developer Kit, extract its `VR-AI-Director-Source-<version>.zip` into a clean directory. Place the Kit's `VR-AI-Director-Source-<version>.zip`, `VR-AI-Director-SourceDependencies-<version>.zip`, `VR-AI-Director-GameBuilder-win-x64.zip`, and `SHA256SUMS` in that extracted project's `artifacts/`. Obtain the separately distributed installer `VR-AI-Director-Setup-<version>.exe`, verify it against that `SHA256SUMS`, and put it in the same `artifacts/` directory. From the extracted project run `dotnet test VRAIDetector.slnx`, then `python3 scripts/stage-website-release.py <version>` and `cd backend && npm ci && npm test`. Run this in a disposable extraction: staging writes `delivery-assets/release/` and the two backend JSON files there. It does not contact Cloudflare. The source archive includes the libobs startup effects, Unity director package, exact `build-service/AutoDirector-link/VRAIDirectorLink.cs` used by `scripts/build-gamebuilder.sh` and link simulation tests, and public integration ZIPs. With the .NET 10 SDK on `PATH` (or `DOTNET_BIN` set), a clean Game Builder rebuild can use `scripts/build-gamebuilder.sh` without a sibling AutoDirector checkout or an old artifact. Native Windows and Unity execution still require their respective hosts.

The Worker joins the parts with native `pipeTo` into a `FixedLengthStream`, so large files use almost no Worker CPU and a failed part ends the download with an error instead of a short file. A JavaScript copy loop hit Cloudflare's CPU limit and cut the 277 MB bundle off at 88 MB. Range requests for split files return 200 with the full file.

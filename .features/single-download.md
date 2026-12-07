# Single download: installer carries everything, one developer kit (2026-11-20)

## Intent
Players download one file. The 0.4.1 installer (73 MB) carries the app, .NET, the media runtime, game plugins and Microsoft's
Visual C++ x64 redistributable, so setup works offline. Source, the media source dependencies, the Game Builder and
SHA256SUMS go into one `VR-AI-Director-DeveloperKit-<version>.zip` (stored, ~309 MB). The headset makers' PC apps
(Meta Quest Link, SteamVR, Virtual Desktop) cannot be bundled and are still installed separately.

## Changes
- `packaging/Install-MediaRuntime.ps1`: runs `$PSScriptRoot\vc_redist.x64.exe` (bundled) instead of downloading; same
  SHA-256 pin, Authenticode check and registry check. Errors print and exit 1.
- `scripts/fetch-vc-redist.sh` (new): fetches aka.ms vc_redist.x64.exe into `runtime/prerequisites/`, refuses a file
  that doesn't match the pin read from the .ps1.
- `packaging/installer.nsi`: requires `/DVC_REDIST`, extracts it to `$PLUGINSDIR` only (not Program Files); 0.4.1.
- `scripts/build-release.sh`: runs fetch-vc-redist.sh, passes VC_REDIST, runs makensis with `LC_ALL=en_US.UTF-8`
  (makensis 3.13 aborts with std::bad_alloc under the C locale), output Setup-0.4.1.exe.
- `scripts/verify-release.py`: extracts `$PLUGINSDIR/vc_redist.x64.exe` from the installer with 7zz and checks the pin.
- `scripts/audit-media-runtime.py`: still forbids the VC installer in the app folder (message updated).
- `scripts/stage-website-release.py`: builds and verifies the developer kit; stages setup, devkit and gamebuilder parts.
  The portable zip is dropped from the website SHA256SUMS.
- `backend/src/site.ts`: lists installer, developer kit, SHA256SUMS; `unlistedFiles` = Game Builder (game-PC guides link
  to it directly). `backend/src/downloads.ts`: allows unlisted files; source zip no longer served alone.
- Tests: `backend/tests/static-release.test.ts`, `backend/tests/release.test.ts`.
- Version 0.4.0 → 0.4.1: App csproj, AppBootstrap.cs, MainWindow.Updates.cs, verify/package scripts. Game Builder stays 0.4.0.
- Docs: README-WINDOWS.txt, THIRD-PARTY-NOTICES.md, docs/MEDIA_IMPLEMENTATION.md, docs/IMPLEMENTATION_PLAN.md.

## Risks
- Microsoft's redistribution right comes with a Visual Studio licence (Community counts); the owner should hold one.
- A new Microsoft vc_redist version fails the build until the pin and minimum version are updated.
- Old direct links to Source/SourceDependencies zips now 404 (they live in the kit).

## Removal
Restore `.features/originals-2026-11-20/before-single-download.tgz` (tar xzf from the repo root), delete
`scripts/fetch-vc-redist.sh` and this file, rebuild with build-release.sh, re-stage, npm test, deploy.

## Follow-up 0.4.2 (2026-11-20): retired catalog addresses
- `LocalSettingsStore.LoadAsync` replaces a saved CatalogUrl that is blank or on a shut-down host
  (vr-ai-detector-catalog.vr-ai-detector-catalog.workers.dev, download.vr-ai-detector-catalog.workers.dev) with the built-in one.
- Tests: `tests/VRAIDetector.Services.Tests/LiveCatalogTests.cs` (live catalog fixture, retired addresses; fail without the fix),
  `tests/VRAIDetector.App.Tests/LiveLibraryUiTests.cs` (library shows all 6 Steam Mono VR games).
- Google sign-in: `backend/wrangler.jsonc` vars GOOGLE_CLIENT_ID; secret GOOGLE_CLIENT_SECRET set by the owner.
- Removal: restore `.features/originals-2026-11-20/before-retired-catalog.tgz`, delete the two test files and the fixture.

# Three-reviewer code review and fixes (2026-11-21/22, released in 0.4.7)

Three Opus reviewers (high effort) each covered one area and listed every loop. The judge scored each report:

| Area | Loops | Findings | Score |
|---|---|---|---|
| App UI | 53 | 12 + 9 low, 3 proven with tests | 9/10 |
| Services and media | 65 | 15, root cause of the D3D11 -1 proven by running libobs' own code | 10/10 |
| Backend, builder and scripts | 170 | 21, 2 reproduced | 9/10 |

All three scored 8 or more, so no second round was needed. Every finding below was checked against the code before it was fixed.

## Root causes found
- **D3D11 video start failed with -1 on Windows.**
  - The libobs data path had backslashes, and libobs finds an effect's folder with `strrchr(file, '/')` (`util/cf-lexer.c` `insert_path`).
  - So `#include "color.effect"` failed, `default.effect` was NULL, and `obs_init_graphics` returned -1 without logging anything.
  - Fix: `EmbeddedMediaEngine.ObsPath` (forward slashes) for the data path and module paths, plus a writable module config folder.
- **Game links stalled telemetry on Windows.** Every link (kit, VGun, North Star, Steam plugin, build runtime) read commands on one thread and wrote telemetry on another, on a synchronous pipe handle.
  - Windows serialises synchronous I/O per file object, so telemetry waited behind the pending read until a command arrived.
  - `PipeOptions.Asynchronous` is not an option: Unity's Mono maps it to PIPE_NOWAIT, which makes the pipe non-blocking (checked by decompiling `System.Core`).
  - Fixes:
    1. **App:** `DirectorPipeClient` pings a game that has been silent for 300 ms. This helps every shipped game, since all of them ignore non-command messages.
    2. **Kit link and runtimes:** on Windows they now read only bytes that `PeekNamedPipe` reports and write telemetry, all on one thread.
    3. **Steam plugin:** rebuilt as 1.2.0 and pinned in the 6 Steam entries.

## App fixes
- **Preview:** only the preview window that owns the libobs display may detach it (Avalonia destroys a replaced host late). Attach failures are logged instead of thrown.
- **RunAsync:**
  - Returns whether the action ran, and says when an action has to wait.
  - End stream, Stop game, Stop recording, audio and director commands run alongside a long "Prepare game".
  - Only session actions mark the session record failed.
- **Game process:** watched with `Exited`. Restarts are followed, the session ends when the game closes, and Stop game kills only that process.
- **Smaller fixes:**
  - Prepare doesn't overwrite a running game's state.
  - Sidebar shows readable stage names.
  - Director page updates its decisions in place.
  - Account copy of a session is deleted before the local one.
  - Headset watch survives a failed close.
  - Director controls resync after a failed command.
  - Library Launch passes the game.
  - Audio filters build on the shown state.
  - Settings roll back when a save fails.
  - Window lookups run off the UI thread.
  - A stream that drops on its own is logged and announced.
  - History sync reruns if asked mid-sync and logs all errors.
  - Log list refreshes throttled.
  - Failed covers retry, with a read timeout.
  - Cancelled developer login is discarded.
- **Removed:** the "Reduce motion" switch (the app has no animations) and the dead `PopulateCatalogList`.

## Services fixes
- **Settings:** a stale saved engine folder is replaced.
- **Catalog:** a large error page still falls back to the saved library.
- **Prepared games:** one bad export folder no longer hides the rest.
- **Update check:** extra fields in the response are allowed.
- **Log:** secrets are removed before messages are cut; libobs errors after start-up go to the log.
- **libobs log formatting:** uses ucrtbase `__stdio_common_vsprintf` (msvcrt didn't know `%zu`).
- **BepInEx removal:** never deletes another mod's files and doesn't follow junctions.
- **Downloads:** stop after 60 s without data.
- **Director pipe:** keeps listening on unexpected answers and always resets on disconnect.
- **Steam:** process handles are disposed.
- **Account sync:** sessions are saved in one write.

## Backend, builder and scripts fixes
- **Login:**
  - Only failures count toward the global cap, and IPv6 is counted per /64.
  - A legacy uppercase hash is accepted.
- **Downloads:** a Range request on a joined file gets 200 with the whole file. `HEAD /` works.
- **Automatic builds:**
  - A dispatch network error marks the build failed.
  - Repo-name case is ignored.
  - Each build gets its own release; none is ever replaced.
  - `publish.py` no longer sends the refused "published" status.
  - The workflow documents the Unity-credential exposure.
- **Game Builder:**
  - Tag is the archive hash, with no delete/recreate.
  - Repo name normalised and licence enforced on publish.
  - Output inside the build folder is refused.
  - Runtime builds need a matching profile.
  - No hang on lingering child processes, and the line list is thread-safe.
  - Git LFS is detected anywhere in the checkout.
  - File errors give a short message.
  - Version 0.5.0.
- **Scripts:**
  - The version is read once, from `VRAIDetector.App.csproj`, and passed to NSIS as `/DVERSION`.
  - `assert` replaced by real checks.
  - The e2e server no longer dies after 10 minutes.
  - New `scripts/build-gamebuilder.sh` (run by `build-release.sh`) rebuilds the Game Builder kit with the current link.
- **Installer:** keeps the `/D=` folder, upgrades in place, and runs the old uninstaller first so stale files go.

## Not verified
Nothing here has run on Windows or in Unity: the libobs fix, the pipe fixes, the installer changes and the game process watch.

## Originals
`.features/originals-2026-11-21/` holds the app, sources, backend and scripts, the plugin, and the AutoDirector link.

## Released as 0.4.7 (2026-11-22)
- **Tests before building:** App 46, GameIntegration 83, Media 42, Services 79 (1 skipped), GameBuilder 19, backend 57.
- **Build:** `verify-release.py` passed.
- **Installer:** sha256 `943ce92a…97a4`, version 0.4.7.0. Worker version 8783a5e9.
- **Downloaded back from the live site:** the installer, the DeveloperKit and the Game Builder (now rebuilt with the fixed link) all match SHA256SUMS.
- **Range and HEAD:** a Range request gets 200 with the full file; `HEAD /` gets 200.
- **Library:**
  - Plugin 1.2.0 is served (sha256 `113b1817…12c2`), and the 6 Steam D1 entries point at it.
  - The live library (8 games) passes the app's own validator.

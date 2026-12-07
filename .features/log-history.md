# Settings → Log history (2026-11-21, released in 0.4.6)

## Intent
The user asked for a log history in Settings, so the player and whoever helps them can see what caused a problem.

## What it does
- **Store:** `VRAIDetector.Core.AppLog` keeps entries (time, level, area, message) in memory, at most 1000, and in `<data folder>/logs/app-log.txt`.
  - The file is tab-separated, one entry per line.
  - Past 512 KB, the file rotates to `app-log.1.txt`.
  - Entries are reloaded at start-up.
  - Values registered with `AddSecret` (the stream key, when it's saved or read to go live) are replaced with `[REDACTED]` before anything is kept.
- **Wiring:** `AppServices.Log` is in memory by default; `AppBootstrap` gives it the data folder. `App.cs` logs unhandled exceptions and unobserved task failures.
- **What gets logged:**
  - Start-up: app version and OS, service errors, number of games, the video engine's state and all its diagnostics messages (including the libobs start-up lines from the 0.4.6 libobs-startup-log change), windows and audio devices found.
  - Every `RunAsync` action: started, finished, canceled, or failed with the message and exception type.
  - The game launch: process, director connected or the reason it didn't, which windows were found, and what was captured.
  - Director connection changes.
  - Video engine changes: picture captured or lost, stream started or stopped, recording, new LastError, changed diagnostics.
- **UI:** `MainWindow.LogHistory.cs`, a new "Log history" tab in Settings.
  - Copy log copies the whole history with a version/OS header.
  - Open log folder, Problems only / Show everything, and Clear log (with a confirmation).
  - Newest first, at most 300 rows, with selectable text. Updates live while the tab is open.

## Tests
- `tests/VRAIDetector.Services.Tests/AppLogTests.cs`: entries survive a restart, secrets are never kept, the file rotates, and Clear removes everything.
- `tests/VRAIDetector.App.Tests/DirectorTimeoutUiTests.cs`: extended so a director timeout is logged and shown in the tab, and Problems only hides info rows.

## Originals
- `.features/originals-2026-11-20/before-log-history.tgz`
- `.features/originals-2026-11-20/before-log-history-2.tgz` (App.cs)

## Removal
1. Restore the originals.
2. Delete `AppLog.cs`, `MainWindow.LogHistory.cs` and `AppLogTests.cs`.
3. Revert the test extension.
4. Log files already written on PCs stay in `%LOCALAPPDATA%\VR AI Detector\logs` until the user deletes them.

## Released as 0.4.6 (2026-11-21)
- **Tests before building:** App 43, GameIntegration 80, Media 40, Services 76 (1 skipped), GameBuilder 19, backend 55.
- **Installer:** sha256 `819278b8…388a`, 72,998,242 bytes. Worker version 67182285.
- **Downloaded back from the live site:** the installer, the DeveloperKit and the Game Builder all match SHA256SUMS.

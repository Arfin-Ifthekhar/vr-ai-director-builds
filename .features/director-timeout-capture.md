# Capture the game even when its director doesn't answer (2026-11-20, released in 0.4.4)

## Problem
On the Windows PC, VGun was launched from the app with 0.4.3. The app stayed on "Launching", showed NO PROGRAM FOOTAGE, and refused to go live ("A ready Windows preview and hardware encoder are required").

Cause, from the code:
- `DirectorPipeClient` waited 20 s for the game's pipe, using its own CancellationToken timer. When the timer ran out it threw an OperationCanceledException.
- `RunAsync` treats that exception as the player cancelling, so it showed no error and left the phase at "Launching".
- The window capture ran only after the director connected, so the game's window was never captured and there was no preview.
- VR games can take more than 20 s to reach their scripts, because the OpenXR runtime (Quest Link) starts first.

Not yet known: why VGun's link didn't answer within 20 s. It may have been a slow start, or something else. That needs the game's Player.log.

## Change
- **`DirectorPipeClient`:**
  - `ConnectTimeout` now defaults to 60 s.
  - When that limit runs out, it throws `TimeoutException("The game didn't answer within N seconds.")` instead of a silent cancel.
- **`MainWindow.StudioLibrary.cs`:**
  - New `ConnectDirectorAndCaptureAsync`, used by Launch and by Retry connection.
  - It captures the window even when the director fails.
  - When the director fails, it says so, including whether the player can still go live, and points to Retry connection and the game's Player.log.
- **`MainWindow.StudioReference.cs`:** Retry connection is also shown while the director isn't connected.
- **`MainWindow.cs`:** new phase "DirectorUnavailable", shown as "Director not connected".
- **`UiReadiness.OutputBlocker` and `MainWindow.Controls.cs`:** Go live now says which part is missing (picture, encoder or video engine) instead of a generic message.

## Tests
- `tests/VRAIDetector.GameIntegration.Tests/ConnectTimeoutTests.cs`
- `tests/VRAIDetector.App.Tests/DirectorTimeoutUiTests.cs`

Both fail when the old behaviour is put back. Results: GameIntegration 80 passed, App 43, Services 73 (1 skipped).

## Originals
`.features/originals-2026-11-20/before-director-timeout.tgz`

## Removal
1. Restore the six files from the tgz.
2. Delete the two test files.

## Released as 0.4.4 (2026-11-20)
- **Version bump:** originals in `.features/originals-2026-11-20/before-0.4.4-bump.tgz`.
- **Tests before building:** App 43, GameIntegration 80, Media 28, Services 73 (1 skipped), GameBuilder 19, backend 55.
- **Build:** `verify-release.py` passed.
- **Installer:** sha256 `a2d66d68…d80c`, 72,976,660 bytes. Worker version 29303fc5.
- **Downloaded back from the live site:** the installer, the DeveloperKit and the Game Builder all match SHA256SUMS. `/v1/app-release` reports 0.4.4.

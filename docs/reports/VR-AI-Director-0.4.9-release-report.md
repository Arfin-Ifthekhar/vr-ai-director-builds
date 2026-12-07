# VR AI Director 0.4.9 — crash fix and play-time usability

Published 26 November 2026. Site: https://download.vr-ai-director.workers.dev/

## Why
A teammate's screen recording (2026-11-26 17-50-29.mp4) showed the app vanishing in all three game sessions (VGun at 11:14, North Star at 16:54 after "NorthStar.exe is not responding", VGun at 20:30); the teammate reopened it from the Start menu each time. The app's managed code catches its errors, and nothing in the app closes itself, so the likely cause is a native crash in libobs' `game_capture`, which injects a graphics hook into the game. The cause is not confirmed: the teammate's `app-log.txt` was not available.

## Changes
- **Capture:** `window_capture` with Windows Graphics Capture (`method=2`, no cursor, client area) replaces the injecting `game_capture`. Nothing is loaded into the game. `libobs-winrt.dll` is bundled.
- **Crash report:** a `logs/running.txt` marker is written at start-up and removed on a clean close. If it is still there at the next start, a dialog shows the previous run's last 30 log lines with Copy report. The log records "Starting window capture of …" before the native call.
- **Usable while playing:** Unity games launch with `-screen-fullscreen 0 -screen-width 1280 -screen-height 720`. The headset view is unchanged.
- **UI fixes:**
  - The Get started checklist shows "Checking your setup…" until settings load, and "Checking your sign-in…" until the account is restored.
  - The window stays hidden until its first frame is drawn (1.5 s fallback).
  - The setup card's Cancel button shows only while a game is being set up.
  - Re-drawing a page keeps its scroll position, and covers that have already loaded show at once.
  - Progress reads "N% overall" and "N% of this step".
  - The AI director card says "Launch a game to start directing." when a game is set up.
  - Steam games get their own "not tested" wording.

## Tests run
- .NET: App 48, GameIntegration 84, Media 50, Services 86 (1 skipped), GameBuilder 19. All passed.
- New tests cover unclean-exit detection, the windowed launch options and window capture.
- Backend: 57 passed.
- Native audit: 94 libobs exports, 28 x64 binaries.
- The downloads from the live site match the published checksums. The catalog was unchanged by the deploy.

```text
VR-AI-Director-Setup-0.4.9.exe            46f189727eadf11a2d7ca9d8c50f23bcc6b69a1b2a344cd0f0cb62bf1767ca38
VR-AI-Director-DeveloperKit-0.4.9.zip     d12e116a17a402500a98e3277c91b1f4f3f091b82d2975b5bb629c5f0b38308b
VR-AI-Director-GameBuilder-win-x64.zip    4c6ad801498d7ed5b30a0a8d882ecf8db4d956c4357908301401b67fd6dd5091
```

## Not verified
Nothing was run on Windows. Still unverified:
- Window capture showing the game's picture
- Unity honouring the windowed options
- The crash no longer happening
- The look of the start-up window

---

# 0.4.10 — the real crash cause (published 27 November 2026, Worker version 38bd0ab6)

The 0.4.9 crash report from a teammate's laptop (Windows 10.0.26300, Intel UHD + RTX 3050 Laptop) showed the cause:

```text
App: Crashed: System.InvalidOperationException: Unable to create child window for native control host. Application manifest with supported OS list might be required.
```

The error came the same second North Star launched.
- **Cause:** the app had no Windows manifest. Windows then treats it as an app written for Vista and refuses the layered child window Avalonia uses to host the native program preview.
- **Why at launch:** Studio only places that preview once a game is running. So every launch closed the app, in every version so far. That matches Ketch's report.
- **What 0.4.9 got wrong:** its window-capture change was never reached. It's still useful on hybrid laptops: there the video engine runs on the Intel card while games run on the NVIDIA card.

**Fix**
- `app.manifest` declares Windows 8.1, 10 and 11 support and keeps `asInvoker`. The installer's `VRAIDirector.exe` includes it.
- If Windows still refuses the preview window:
  - Studio shows "Preview can't be shown on this PC · the game is still captured".
  - Streaming and recording keep working.
- Errors that reach the UI dispatcher are logged and the app keeps running. It only gives up if more than 20 errors happen within 10 seconds.

**Tests:** .NET 290 passed (1 skipped), including new manifest and preview-error tests. Backend 57 passed.

**Live downloads** match their checksums, and the catalog was unchanged by the deploy:

```text
VR-AI-Director-Setup-0.4.10.exe           8d47b0f10bcf41765670d77975e9cb13dc7918c7b4ff468b96a75484211cd7ea
VR-AI-Director-DeveloperKit-0.4.10.zip    dc6be18af976a5633ef497e59b18e936d57d3d5fe57fdabe6aaf34c81ea88376
VR-AI-Director-GameBuilder-win-x64.zip    ddf80db0786ea1b9649aff7ff7342a6b9345699a8046f584c09fcfe68e1be8a1
```

**Not run on Windows yet.** Also not done: OBS logs "UI task could not be queued, there's no UI task handler!" (probably after an audio device change). The app doesn't register an OBS UI task handler yet.

---

## 0.4.11 — AI director no longer blocks Go live; VGun's link fixed (published 2026-11-27)

**What the 0.4.10 log showed.** First Hand and North Star connected in 6–8 s. VGun never connected, in every launch.
Meanwhile Launch game waited 60 s for the director and then showed a dialog, so Go live and Retry connection were refused
("Launch game is still running") until the player closed that dialog.

**Root cause (VGun).** VGun is built with Unity 2020.3.39f1. That version's Mono System.Core has a stub
NamedPipeServerStream: its constructor only throws NotImplementedException. VGun's link retried every 0.2 s and never
created its pipe, so no app version could have connected. Unity 6 (North Star, First Hand) ships a working implementation.

**Fixes**
- App: Launch ends once the game window is captured, so Go live works right away. The director connects in the
  background and keeps retrying while the game runs. There is no blocking dialog: a notification appears instead, and the
  failure is written to the log once. Stop game, closing the game and closing the app all stop the retries.
- Link source (build-service/AutoDirector-link/VRAIDirectorLink.cs): a new VRAIDirectorPipe class. It uses
  NamedPipeServerStream where that works. On Windows, when that class isn't implemented, it creates the same pipe with
  CreateNamedPipe, ConnectNamedPipe, ReadFile and WriteFile: one instance, byte mode, remote clients rejected.
- Game Builder: refuses a Mono build whose System.Core has the stub, unless the build carries VRAIDirectorPipe.
  Checked on the real files: VGun's is flagged, North Star's passes.
- VGun build e478d64: the published 8926f00 build plus VRAIDirector.LinkPipe.dll (the same class, compiled against
  VGun's own Unity 2020 libraries) and a Mono.Cecil patch. The patch changes only the link's pipe creation; the rest of
  the decompiled link is identical. No game assets were changed.

**Verified:** App 50, GameIntegration 84 (including the real link running in simulation), Media 50, Services 86,
GameBuilder 23, backend 57. The Win32 pipe path has **not** run on Windows: it needs a headset test on the teammate's PC.

**Teammate follow-up:** in VGun's Unity project, replace VRAIDirectorLink.cs with the current one from the Game
Builder's AutoDirector-link folder, so the next build doesn't need the binary patch.

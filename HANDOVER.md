# VR AI Director — project handover

This guide is for the students who continue VR AI Director next semester. It explains what the project is, where every file lives and what it does, which tools and services it uses, how to build, run, change and release it, what is finished, and what is still open. Read it top to bottom once; afterwards use the table of contents.

Handover date: 7 December 2026. App version at handover: **0.4.11** (live since 27 November 2026). Current app version: **0.4.12** (10 December 2026).

## Contents

1. [What the project is](#1-what-the-project-is)
2. [Status at handover](#2-status-at-handover)
3. [Live services and links](#3-live-services-and-links)
4. [How the system fits together](#4-how-the-system-fits-together)
5. [Repository map](#5-repository-map)
6. [Source code reference (every file)](#6-source-code-reference)
7. [Tools, libraries, services and websites](#7-tools-libraries-services-and-websites)
8. [Getting started: build, test and run](#8-getting-started-build-test-and-run)
9. [Common tasks (how to change and extend it)](#9-common-tasks)
10. [Game ↔ app protocol](#10-game--app-protocol)
11. [Features and improvements by version](#11-features-and-improvements-by-version)
12. [Accounts, secrets and ownership transfer](#12-accounts-secrets-and-ownership-transfer)
13. [Known issues and suggested next steps](#13-known-issues-and-suggested-next-steps)
14. [Project history and the archive folder](#14-project-history-and-the-archive-folder)
15. [Glossary](#15-glossary)

---

## 1. What the project is

VR AI Director is a **Windows desktop app** for people who stream VR games. While the player wears the headset, the app runs an *AI camera director* inside the game: virtual spectator cameras follow the action, and the director picks the best shot from moment to moment (wide, follow, orbit, close-up). The app captures that spectator view, previews it, records it and streams it straight to **YouTube Live**. The player's own headset view is never changed.

It has four parts:

| Part | What it is | Where |
|---|---|---|
| Desktop app | C# / .NET 10 / Avalonia app for Windows x64, with an embedded video engine (libobs from OBS Studio 33.0.1) for capture, hardware H.264 encoding and RTMPS streaming. No separate OBS install. | `src/`, `tests/` |
| Director inside the game | Unity C# code that runs the spectator cameras and talks to the app over a local named pipe. Three variants: a BepInEx plugin for Steam games, a Unity package built into open-source games, and the AutoDirector link for our own team's games. | `plugins/`, `build-service/` |
| Online service | Cloudflare Worker (TypeScript) + D1 database: the shared game library, the download website, developer login, Google sign-in for players, session history and automatic game builds. | `backend/` |
| Game build tools | A GitHub Actions workflow that builds open-source Unity VR games with the director inside, and a command-line Game Builder for building and packaging games on your own PC. | `.github/workflows/`, `build-service/`, `src/VRAIDirector.GameBuilder/` |

The games in the library at handover are our team's three Unity games (**VGun**, **North Star**, **First Hand**, all marked *Supported*) and six Steam games (*Unverified*: nobody has tested them with a headset).

---

## 2. Status at handover

**Works and is tested automatically (on macOS):**
- The whole solution builds; 293 .NET tests pass (1 skipped) across 5 test projects, and 57 backend tests pass.
- The live website, catalog, developer login, Google sign-in, session history sync, automatic builds and the download of the current app version.

**Built and released, but not yet confirmed on Windows hardware with a headset:**
- The video engine on the team's Windows laptop (Intel + NVIDIA graphics). Versions 0.4.5–0.4.10 fixed one start-up and crash cause each; 0.4.10 fixed the crash on every game launch and 0.4.11 made "Go live" independent of the AI director connection. A full live stream on that PC with 0.4.11 has not been reported yet.
- VGun's director connection. VGun is built with Unity 2020.3, whose Mono library has no working `NamedPipeServerStream`, so the link opens the pipe through the Windows API directly (`VRAIDirectorPipe`). This path has never run on Windows yet.
- All three team games and all six Steam games need a headset test (see [Known issues](#13-known-issues-and-suggested-next-steps)).

**Not measured yet:** the 500 ms "game event → preview" target. `LocalLatencyMs` is always empty on purpose; see section 13.

---

## 3. Live services and links

| What | Address |
|---|---|
| Website and downloads | https://download.vr-ai-director.workers.dev/ |
| Installer 0.4.12 | https://download.vr-ai-director.workers.dev/downloads/VR-AI-Director-Setup-0.4.12.exe |
| Game library (JSON) | https://download.vr-ai-director.workers.dev/v1/catalog?features=steam |
| Latest app version (JSON) | https://download.vr-ai-director.workers.dev/v1/app-release |
| Service health | https://download.vr-ai-director.workers.dev/health |
| This repository | https://github.com/Arfin-Ifthekhar/vr-ai-director-builds |
| Game downloads | GitHub Releases of this repository (one release per game build; the catalog pins each by SHA-256) |
| App release files | GitHub release `app-v0.4.12` of this repository (installer, developer kit, Game Builder, checksums) |
| Team game sources | VGun: https://github.com/Jetss3/VGuns-Unity-VR · First Hand: based on https://github.com/oculus-samples/Unity-FirstHand (team fork: islomobidov751-code/Unity-FirstHand) · North Star: based on https://github.com/oculus-samples/Unity-NorthStar |

The GitHub account was renamed from `VR-AI-Director-hub` to `Arfin-Ifthekhar`. GitHub redirects the old name, so old links and the game download URLs in the catalog still work. See section 13 for the config values that still use the old name.

---

## 4. How the system fits together

```mermaid
flowchart LR
  subgraph PC["Player's Windows PC"]
    App["VR AI Director app<br/>(Avalonia, .NET 10)"]
    Engine["Embedded video engine<br/>(libobs 33.0.1, D3D11, NVENC/AMF/QSV)"]
    Game["VR game (Unity, Mono)<br/>+ director inside"]
    Headset["Headset app<br/>(Quest Link / SteamVR / Virtual Desktop)"]
    App -- "launch with VRAIDETECTOR_PIPE + TOKEN" --> Game
    App <-- "named pipe: hello, commands, telemetry" --> Game
    Engine -- "window capture of the game's<br/>desktop mirror (spectator view)" --> Game
    App --- Engine
    Game --- Headset
  end
  Engine -- "RTMPS H.264/AAC" --> YouTube["YouTube Live"]
  App -- "HTTPS" --> Worker["Cloudflare Worker 'download'<br/>+ D1 'vr-ai-detector-catalog'"]
  App -- "Sign in with Google<br/>(browser, loopback + PKCE)" --> Google["Google OAuth"]
  Worker -- "code exchange" --> Google
  Worker -- "workflow_dispatch" --> GH["GitHub Actions<br/>build-game.yml"]
  GH -- "release ZIP + manifest" --> Releases["GitHub Releases"]
  App -- "download game ZIP (SHA-256 pinned)" --> Releases
```

A session, step by step:

1. The app reads the game library from the Worker (`/v1/catalog`).
2. **Prepare:** the app downloads the game ZIP from GitHub Releases, checks its SHA-256, unpacks it safely into a new export folder and adds any integration packages (`GamePreparationService`). Steam games are found in the player's Steam library instead, and the BepInEx plugin is added to them.
3. **Launch:** the app checks the executable's fingerprint, then starts the game in a 1280×720 window with a fresh pipe name and a random 256-bit token in its environment (`GameLaunchService`).
4. **Capture:** the app captures the game's desktop window as soon as it appears. That window shows the director's spectator camera; the headset keeps the player's view.
5. **Director link:** the app connects to the game's pipe in the background, retrying every 2 s (`DirectorPipeClient`, `StartDirectorLink`). Once connected, the AI director page can lock shots, change style and timing, and shows live telemetry. Going live does not wait for this link.
6. **Go live:** the video engine encodes with the best hardware H.264 encoder it finds and streams over RTMPS to YouTube with the player's stream key, and can record locally.
7. **History:** sessions are saved locally and, if the player signed in with Google, synced to their account.

---

## 5. Repository map

```
.
├── HANDOVER.md                  ← this guide
├── README.md                    ← short front page
├── LICENSE                      ← GPL-2.0-or-later (libobs is GPL, so the app is too)
├── THIRD-PARTY-NOTICES.md       ← licences of bundled third-party code
├── SOURCE-DEPENDENCIES.md       ← where the third-party source code comes from
├── VRAIDetector.slnx            ← .NET solution (all C# projects and tests)
├── global.json                  ← pins .NET SDK 10.0.404
├── Directory.Build.props        ← shared C# settings (nullable, latest language, deterministic)
├── .github/workflows/
│   └── build-game.yml           ← the automatic game build (started by the Worker)
├── src/                         ← desktop app and Game Builder (C#)
│   ├── VRAIDetector.App/        ← Avalonia UI: windows, pages, dialogs
│   ├── VRAIDetector.Core/       ← shared contracts, manifest validation, app log
│   ├── VRAIDetector.Services/   ← settings, catalog, accounts, updates
│   ├── VRAIDetector.Media/      ← embedded libobs video engine
│   ├── VRAIDetector.GameIntegration/ ← game preparation, launch, director pipe, headsets, Steam
│   └── VRAIDirector.GameBuilder/     ← vraid-gamebuilder command-line tool
├── tests/                       ← xUnit tests, one project per src project
├── plugins/
│   ├── UnityDirector/           ← BepInEx director plugin (used for Steam games)
│   └── FirstHand/               ← extra scripts written for the First Hand build
├── build-service/
│   ├── scripts/                 ← Python steps of the build workflow
│   ├── unity-package/com.vraidirector.director/ ← director package built into open-source games
│   ├── AutoDirector-link/VRAIDirectorLink.cs    ← the link file our own games include
│   └── README.md
├── backend/                     ← Cloudflare Worker + D1 (TypeScript)
│   ├── src/                     ← Worker code
│   ├── migrations/              ← D1 database schema
│   ├── catalog/steam-games.json ← Steam game entries
│   ├── scripts/                 ← login, build-service setup, Steam seeding, local test servers
│   ├── tests/                   ← Node test runner tests
│   ├── release.json             ← current app version served at /v1/app-release
│   └── wrangler.jsonc           ← Cloudflare configuration
├── scripts/                     ← build, packaging, release staging and verification
├── packaging/                   ← NSIS installer script, VC++ runtime installer, Windows readme
├── delivery-assets/             ← files the website serves (release parts are generated, not committed)
├── licenses/                    ← licence texts for bundled components
├── tools/
│   ├── game-patches/            ← tools to check and patch teammates' Unity builds
│   ├── CatalogSmoke/            ← small console check of the live catalog
│   └── icon/make_icon.py        ← draws the app icon
├── docs/                        ← technical documents (index: docs/README.md)
│   ├── reports/                 ← release and functional test reports
│   ├── user-guide/              ← player Quick Start Guide (PDF + HTML source)
│   ├── design/                  ← Prism UI design concept and screen atlas
│   └── proposal/                ← revised project proposal
├── .features/                   ← change ledgers: why and how each larger feature was added
└── archive/                     ← earlier semester work (see section 14)
```

Not in Git (rebuilt or downloaded by scripts, or private): `.tools/` (local .NET SDK), `artifacts/` (build outputs), `runtime/` (libobs DLLs and their source archives), `plugins/dependencies/`, `plugins/artifacts/`, `delivery-assets/release/`, `.private/` (secrets), every `bin/`, `obj/`, `node_modules/`.

---

## 6. Source code reference

### 6.1 Desktop app — `src/VRAIDetector.App`

The UI is built in C# code (no XAML). `MainWindow` is one `partial class` split over many files, one per page or feature. `Ui.cs` holds the small control factory every page uses.

| File | What it does |
|---|---|
| `Program.cs` | Entry point. Also runs the headset check in a short-lived second copy of the app, so the OpenXR runtime's DLL never loads into the main app. |
| `App.cs` | Avalonia application: theme, styles (pearl glass look), global error handling that logs instead of closing the app. |
| `MainWindow.cs` | Window, navigation sidebar, page switching, start-up loading (settings, prepared games, stream key), director status text, closing. |
| `MainWindow.StudioReference.cs` | **Studio** page: program preview, metrics, director / destination / audio inspectors. |
| `MainWindow.StudioLibrary.cs` | Launching and stopping a game, capturing its window (`CaptureGameWindowAsync`), the background director connection with retries (`StartDirectorLink`, `DirectorLinkLoopAsync`, `StopDirectorLinkAsync`), Retry connection. |
| `MainWindow.LibraryReference.cs` | **Game library** page: cards, search, compatibility, game setup and launch. |
| `MainWindow.Pipeline.cs` | Game setup progress: each step, size, time left, "ready to launch" notice. |
| `MainWindow.SteamGames.cs` | Steam game cards: cover art, "Get it in Steam", install check, Remove director. |
| `MainWindow.DirectorReference.cs` | **AI director** page: shot lock, style, smoothing, minimum shot time, recent shots, live telemetry. |
| `MainWindow.DirectorPresets.cs` | Saved director presets (save, apply, delete). |
| `MainWindow.CameraSheet.cs` | Camera picker sheet. |
| `MainWindow.AudioReference.cs` | **Audio** page: game audio and microphone, volumes, mute, microphone filters. |
| `MainWindow.BroadcastReference.cs` | **Broadcast** page: YouTube stream key (stored encrypted), output summary and settings. |
| `MainWindow.GoLiveReview.cs` | Pre-flight check before going live (director, preview, local delay, encoder). |
| `MainWindow.Controls.cs` | Shared controls for sliders, starting/stopping streaming and recording, session status. |
| `MainWindow.TopActions.cs` | Top bar: search, notifications, profile. |
| `MainWindow.SessionsReference.cs` | **Sessions** page: local and account session history, delete. |
| `MainWindow.Headset.cs` | **Headset** page: which headset apps are installed and running, which is the OpenXR runtime, how to connect each headset. |
| `MainWindow.HealthReference.cs` | **System health** page: video engine status, encoders, pipeline, Copy diagnostics. |
| `MainWindow.SettingsReference.cs` | **Settings** page: general, appearance, shortcuts, storage, developer access. |
| `MainWindow.SettingsHealth.cs` | Settings and health data loading (devices and windows listed off the UI thread), saving settings safely. |
| `MainWindow.LogHistory.cs` | Settings → **Log history**, with Copy log. |
| `MainWindow.Account.cs` | **Sign in with Google**: account card, browser sign-in dialog, history sync in the background. |
| `MainWindow.Builds.cs` | Settings → **Developer access**: build a game from GitHub, follow build progress, import a manifest from the Game Builder, mark Supported/Unverified. |
| `MainWindow.DialogsCreator.cs` | Floating dialogs and the developer login. |
| `MainWindow.Updates.cs` | Check for updates and open the download page. |
| `MainWindow.CrashReport.cs` | If the app closed unexpectedly last time, shows the last log lines at the next start. |
| `MainWindow.GettingStarted.cs` | "Get started" checklist on Studio, ticked from the app's real state. |
| `MainWindow.WorkspaceGuide.cs` | Workspace guide dialog. |
| `MainWindow.Links.cs` | Opens fixed HTTPS links in the browser. |
| `MainWindow.ReferenceComponents.cs` | Shared page pieces (tabs, info banners, two-card rows). |
| `NativePreviewHost.cs` | A native child window (HWND) that libobs draws the live preview into. |
| `UiReadiness.cs` | Decides whether setup, streaming and recording are allowed, and explains why not in the player's words. |
| `Ui.cs` | Control factory: text styles, cards, buttons, toggles, inputs, secret inputs. |
| `LandscapeIllustration.cs` | Decorative artwork shown when there is no game picture. |
| `VRAIDetector.App.csproj` | **The one place the app version is set** (`<Version>`). Every build and release script reads it. |
| `app.manifest` | Windows compatibility manifest. Without it Windows refused the preview's child window and the app closed (fixed in 0.4.10). |
| `appsettings.json` | Public catalog and update URL only. |
| `Assets/` | App and installer icons. |

### 6.2 Core — `src/VRAIDetector.Core`

| File | What it does |
|---|---|
| `Contracts.cs` | Shared records and interfaces: game manifest, catalog snapshot, settings, director telemetry and commands, media and account service interfaces. |
| `ManifestValidator.cs` | Validates a game manifest on the client (hashes, safe paths, HTTPS URLs, Steam rules). Mirrors `backend/src/manifest.ts`. |
| `AppLog.cs` | Log history kept in memory and in `logs/app-log.txt` in the app's data folder. |
| `AudioProcessingPreferences.cs` | Order and settings of microphone filters. |

### 6.3 Services — `src/VRAIDetector.Services`

| File | What it does |
|---|---|
| `AppBootstrap.cs` | Creates the services at start-up and picks the catalog and update URLs. |
| `CatalogService.cs` | Downloads and caches the game library; developer API calls (add game, builds, Supported/Unverified). |
| `AccountService.cs` | Sign in with Google (OAuth 2.0 for installed apps: browser, loopback redirect on 127.0.0.1, PKCE S256) and session history upload/download. |
| `AppUpdateService.cs` | Reads `/v1/app-release` and compares versions. Never downloads or runs anything itself. |
| `LocalSettingsStore.cs` | Settings and prepared games on disk; the stream key encrypted with Windows DPAPI. Keeps the old "VR AI Detector" data folder name so old installs keep their settings. |
| `Serialization.cs` | Shared JSON options. |

### 6.4 Media engine — `src/VRAIDetector.Media` (Windows only at runtime)

| File | What it does |
|---|---|
| `EmbeddedMediaEngine.cs` | The whole libobs pipeline: start-up, video reset (1280×720, 30 fps), window capture (Windows Graphics Capture), audio, preview, encoders, recording, RTMPS streaming, stop and clean-up. One libobs context per process. |
| `NativeObs.cs` | P/Invoke declarations for the libobs 33.0.1 C API. |
| `HardwareEncoderSelection.cs` | Tries NVIDIA NVENC, AMD AMF and Intel Quick Sync H.264 in a fixed order and keeps the first that works. |
| `GraphicsAdapters.cs` | Lists graphics cards (DXGI) for diagnostics. |
| `StartupDiagnostics.cs` | Start-up evidence file with secrets redacted. |
| `AssemblyInfo.cs` | Lets the test project see internals. |

### 6.5 Game integration — `src/VRAIDetector.GameIntegration`

| File | What it does |
|---|---|
| `GamePreparationService.cs` | Downloads, verifies (SHA-256) and safely unpacks a game into a new export folder; adds integration packages; sets up Steam games (BepInEx + plugin + profile) and removes them again. Rejects path traversal, symlinks, zip bombs and overwriting. |
| `GameLaunchService.cs` | Rechecks the executable fingerprint, starts the game windowed at 1280×720 with the pipe name and token. |
| `DirectorPipeClient.cs` | Connects to the game's named pipe, authenticates with the token, sends commands, reads telemetry, pings a silent game. |
| `HeadsetLinks.cs` | Finds Meta Quest Link, SteamVR and Virtual Desktop and whether each is the active OpenXR runtime. |
| `OpenXrProbe.cs` | Asks the active OpenXR runtime whether a headset is connected (run in the helper process). |
| `SteamGames.cs` | Finds Steam libraries and installed games from `libraryfolders.vdf` and `appmanifest_<id>.acf`. |

### 6.6 Game Builder — `src/VRAIDirector.GameBuilder` (`vraid-gamebuilder.exe`)

| File | What it does |
|---|---|
| `Program.cs` | Commands: `doctor`, `build`, `package`, `publish`. |
| `GameSource.cs` | Checks a GitHub project: open-source licence, exact commit, Unity version. |
| `Builder.cs` | Clones, adds the director package, runs Unity in batch mode, packages. |
| `LocalPackager.cs` | `package`: zips a build you made yourself. Refuses Mono builds whose `NamedPipeServerStream` is a stub (Unity 2020) unless the `VRAIDirectorPipe` fallback is present. |
| `Packager.cs` | Writes the ZIP, SHA-256 values, `build.json` and `manifest.json`. |
| `Publisher.cs` | Uploads the ZIP as a GitHub release with `gh` and completes the manifest. |
| `Tools.cs` | Runs git, Unity, Unity Hub and gh with argument lists, never through a shell. |

### 6.7 Tests — `tests/`

| Project | Covers |
|---|---|
| `VRAIDetector.App.Tests` (50) | Headless Avalonia UI tests: pages, player journey, library, Steam, go-live readiness, director time-out behaviour. |
| `VRAIDetector.GameIntegration.Tests` (84) | Preparation security, pipe protocol, keep-alive, headset detection, Steam, windowed launch. `LinkSimulation/` compiles the real `VRAIDirectorLink.cs` against Unity stubs and a fake OpenXR runtime (`fake_openxr_runtime.c`). |
| `VRAIDetector.Media.Tests` (50) | Engine logic that runs without Windows: data paths, adapter order, start-up log parsing, window capture settings. |
| `VRAIDetector.Services.Tests` (87) | Settings, catalog over HTTP, accounts (also end-to-end against a local Worker), updates, robustness, unclean exit. |
| `VRAIDirector.GameBuilder.Tests` (23) | Builder commands and the stubbed-pipe check. |

### 6.8 Director inside games

| Path | What it is |
|---|---|
| `plugins/UnityDirector/DirectorPlugin.cs` | BepInEx 5 plugin (.NET Standard 2.0). One 1280×720 program camera, four candidate poses, event-aware scoring, smoothing, collision checks, named pipe server, telemetry. Used for Steam games. |
| `plugins/UnityDirector/DeadlineScheduler.cs` | Phase-locked 30 Hz render deadlines. |
| `build-service/unity-package/com.vraidirector.director/Runtime/DirectorRuntime.cs` | The same director as a Unity package, built into open-source games. Starts itself only when the app launches the game, reads `StreamingAssets/vraidirector-profile.json`, finds the head camera of Meta, XR Interaction Toolkit and SteamVR rigs. **Keep it in sync with `DirectorPlugin.cs`.** |
| `build-service/unity-package/.../Editor/VRAIDirectorBuilder.cs` | Batch-mode build entry point: Mono backend, Windows VR loader, profile, player build. |
| `build-service/AutoDirector-link/VRAIDirectorLink.cs` | The link our own games include (in their AutoDirector package). Shows the program camera in the desktop window and serves the pipe. Contains `VRAIDirectorPipe`, the Win32 fallback for Unity 2020 (between the `// <vraidirector-pipe>` markers). |
| `plugins/FirstHand/ControllerHandFallback.cs`, `PalmBlastInput.cs` | Scripts written for the First Hand Windows build: controller-driven hands when hand tracking drops, and the Palm Blast gesture. |

### 6.9 Online service — `backend/`

| File | What it does |
|---|---|
| `src/index.ts` | Router: website, downloads, health, `/v1/app-release`, `/v1/catalog`, developer login/logout, add game, Supported/Unverified, builds; login rate limits; daily clean-up (cron). |
| `src/manifest.ts` | The game manifest schema and its validation (`parseManifest`). |
| `src/accounts.ts` | Google sign-in code exchange, player sessions, session history API. |
| `src/builds.ts` | Automatic builds: records a build, starts the GitHub workflow, accepts progress and the finished manifest from the builder token. |
| `src/downloads.ts` | Serves release files and plugin packages; joins 20 MiB parts while streaming. |
| `src/release.ts`, `src/release-files.json` | Current release metadata (written by `scripts/stage-website-release.py`). |
| `src/site.ts` | The HTML download page. |
| `migrations/0001_catalog.sql`, `0002_builds.sql`, `0003_accounts.sql` | D1 tables: games, developer sessions, login attempts, builds, player accounts, session history. |
| `catalog/steam-games.json` | The six Steam game entries. |
| `scripts/set-developer-login.mjs` | Sets the developer username and password (hash only is uploaded). |
| `scripts/provision-creator.mjs` | One-time creation of the server-side pepper. |
| `scripts/setup-build-service.mjs` | Stores the Unity login and builder token as GitHub and Cloudflare secrets. |
| `scripts/seed-steam-games.ts` | Turns `steam-games.json` into SQL. |
| `scripts/e2e-account-server.mjs`, `verify-login-locally.mjs`, `developer-password.mjs` | Local test servers and helpers. |
| `tests/*.test.ts` | 57 tests: catalog, accounts, builds, login, releases, Steam entries. |
| `release.json` | `{version, downloadUrl, sha256}` served to the app's update check. |
| `wrangler.jsonc` | Worker name `download`, D1 binding `DB`, static assets from `../delivery-assets`, cron, `BUILDS_REPO`, `GOOGLE_CLIENT_ID`. |

### 6.10 Build and release scripts — `scripts/`, `packaging/`

| File | What it does |
|---|---|
| `scripts/build-release.sh` | Full Windows release from macOS: publishes the app self-contained for win-x64, bundles libobs and the VC++ runtime, audits DLL imports, builds the NSIS installer, portable ZIP, source ZIP and checksums, Game Builder. |
| `scripts/fetch-media-runtime.sh` | Downloads the pinned OBS 33.0.1 runtime and its source archives (hash-checked) into `runtime/`. |
| `scripts/fetch-vc-redist.sh` | Downloads Microsoft's VC++ x64 redistributable (hash-pinned) for the installer to carry. |
| `scripts/build-plugin.sh` | Builds the BepInEx plugin against real Unity and BepInEx DLLs (downloaded, hash-checked). |
| `scripts/build-gamebuilder.sh` | Builds `VR-AI-Director-GameBuilder-win-x64.zip`. |
| `scripts/package-release.py`, `verify-release.py`, `audit-media-runtime.py`, `generate-uninstall.py` | Packaging, checks that no secrets are in a release, DLL audit, uninstaller list. |
| `scripts/stage-website-release.py` | Prepares `delivery-assets/release/` (files split into 20 MiB parts) and the release metadata for the Worker. |
| `scripts/smoke-live-catalog.py`, `e2e-account.sh` | Live catalog check; end-to-end account test. |
| `packaging/installer.nsi` | NSIS installer script. |
| `packaging/Install-MediaRuntime.ps1` | Installs the VC++ runtime during setup after checking its hash and signature. |
| `packaging/README-WINDOWS.txt` | Readme placed next to the installed app. |

### 6.11 Build service — `build-service/scripts/` (run by `.github/workflows/build-game.yml`)

`prepare.py` checks the repository, licence and Unity version; `package.py` zips and fingerprints the player; `publish.py` sends the manifest to the catalog; `report.py` reports progress or failure; `common.py` holds shared helpers and the allowed licences.

### 6.12 Tools — `tools/`

`tools/game-patches/` holds the tools used to check and fix teammates' Unity builds before publishing (decompiler `dc`, Mono.Cecil patchers `vgpatch`, `nspatch`, `fhpatch`, remote ZIP reader `rzip.py`). Read its `README.md` before using them. `tools/CatalogSmoke` checks the live catalog; `tools/icon/make_icon.py` draws the icon.

---

## 7. Tools, libraries, services and websites

| Kind | Name and version | Used for | Link |
|---|---|---|---|
| Language/runtime | .NET SDK 10.0.404, C# latest | App, services, tests, Game Builder | https://dotnet.microsoft.com/ |
| UI | Avalonia 11.3.23 (+ Fluent theme, Headless.XUnit for tests) | Desktop UI | https://avaloniaui.net/ |
| Video engine | libobs from OBS Studio 33.0.1 (D3D11, Windows Graphics Capture, WASAPI, NVENC/AMF/QSV, FFmpeg) | Capture, encoding, RTMPS | https://github.com/obsproject/obs-studio |
| Crypto | System.Security.Cryptography.ProtectedData 10.0.0 | DPAPI encryption of the stream key | NuGet |
| Tests | xUnit 2.9.3, Microsoft.NET.Test.Sdk 17.14.1 | .NET tests | https://xunit.net/ |
| Game engine | Unity 2020.3 (VGun), 2022.3 (First Hand), Unity 6 (North Star) | Games | https://unity.com/ |
| Mod loader | BepInEx 5.4.23.6 | Director in Steam games | https://github.com/BepInEx/BepInEx |
| XR | OpenXR, Meta XR / Oculus XR plugin, XR Interaction Toolkit | Headset support | https://www.khronos.org/openxr/ |
| Headset apps | Meta Quest Link / Air Link, SteamVR, Virtual Desktop | Connecting the headset to Windows | — |
| Backend | Cloudflare Workers, D1 (SQLite), Wrangler 4, TypeScript, Node 22, Miniflare, tsx | Online service | https://developers.cloudflare.com/workers/ |
| CI | GitHub Actions, GameCI unity-builder v4 | Automatic game builds | https://game-ci.com/ |
| CLI | GitHub CLI `gh`, git + Git LFS | Publishing builds, releases | https://cli.github.com/ |
| Installer | NSIS (`makensis`), Python 3, `objdump` | Windows installer from macOS | https://nsis.sourceforge.io/ |
| Binary patching | Mono.Cecil 0.11.6, ICSharpCode.Decompiler 9.1 | Checking and patching game builds | NuGet |
| Accounts | Google OAuth 2.0 (Google Cloud project `vr-ai-director`, scopes openid/email/profile) | Sign in with Google | https://developers.google.com/identity |
| Streaming | YouTube Live (RTMPS ingest with stream key) | Output | https://studio.youtube.com/ |
| Microsoft | VC++ 2015–2022 x64 redistributable | Needed by libobs | https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist |
| Development | Claude Code and ChatGPT/Codex were used as AI coding assistants during development | — | — |

---

## 8. Getting started: build, test and run

### 8.1 What you need

- **For code, tests and releases:** macOS (Apple silicon) or Windows, .NET SDK 10.0.404, Node 22.12+, Python 3. For installers also `makensis` and `objdump` (macOS: `brew install makensis binutils`).
- **To run the app for real:** Windows 10/11 x64, a GPU with H.264 hardware encoding, a VR headset with Quest Link / SteamVR / Virtual Desktop, a YouTube channel with live streaming enabled.
- **For games:** Unity Hub with the right Unity version, git + Git LFS, `gh`.

### 8.2 Get the code and build

```bash
git clone https://github.com/Arfin-Ifthekhar/vr-ai-director-builds.git
cd vr-ai-director-builds
dotnet --version            # must be 10.0.404 or a later 10.0.4xx patch (global.json)
dotnet build VRAIDetector.slnx -c Release
```

If you don't want a system-wide SDK, install it into `.tools/dotnet` (ignored by Git) with Microsoft's `dotnet-install.sh --version 10.0.404 --install-dir .tools/dotnet`, then use `.tools/dotnet/dotnet` and set `DOTNET_ROOT=$PWD/.tools/dotnet`.

### 8.3 Run the tests

```bash
dotnet test tests/VRAIDetector.App.Tests -c Release
dotnet test tests/VRAIDetector.GameIntegration.Tests -c Release
dotnet test tests/VRAIDetector.Media.Tests -c Release
dotnet test tests/VRAIDetector.Services.Tests -c Release
dotnet test tests/VRAIDirector.GameBuilder.Tests -c Release
cd backend && npm ci && npm test
```

All of these run on macOS. Expected at handover: 50 + 84 + 50 + 86 (1 skipped) + 23 passed, and 57 backend tests passed.

### 8.4 Run the app

- **On Windows (real use):** install the latest release from the website. To test your own changes on Windows, build a release with `scripts/build-release.sh` (it bundles the libobs runtime from `runtime/`) and install or unzip its output; the engine's file layout is described in `docs/MEDIA_IMPLEMENTATION.md`. The video engine only works on Windows x64.
- **On macOS:** `dotnet run --project src/VRAIDetector.App` opens the UI so you can work on pages, but the video engine, headset check and game launch report that they need Windows.

Player instructions with screenshots: `docs/user-guide/VR-AI-Director-Quick-Start-Guide.pdf`.

### 8.5 Run the backend locally

```bash
cd backend
npm ci
npx wrangler d1 migrations apply vr-ai-detector-catalog --local
npx wrangler dev            # serves the Worker on http://localhost:8787
```

Point the app's Settings → catalog address at it for testing. `scripts/e2e-account.sh` runs the full Google sign-in flow locally with Google simulated.

---

## 9. Common tasks

### Change or add a page in the app
Find the page's `MainWindow.<Page>Reference.cs` file (section 6.1) and build controls with the helpers in `Ui.cs`. Add a headless UI test in `tests/VRAIDetector.App.Tests` (see `PlayerJourneyUiTests.cs`). Keep the design rules in `docs/UI_PARITY.md` and `docs/design/prism-ui/`.

### Add a director command
1. Add the command kind to the contracts in `src/VRAIDetector.Core/Contracts.cs` and send it from `DirectorPipeClient`.
2. Handle it in **all three** director variants: `plugins/UnityDirector/DirectorPlugin.cs`, `build-service/unity-package/.../DirectorRuntime.cs` and `build-service/AutoDirector-link/VRAIDirectorLink.cs`.
3. Update `tests/VRAIDetector.GameIntegration.Tests/ProtocolTests.cs` and the link simulation tests.
4. Rebuild the plugin (`scripts/build-plugin.sh`) and the Game Builder, and give teammates the new link file.

### Add a game to the library
There are three ways:
- **Your own Unity game with AutoDirector:** add `VRAIDirectorLink.cs` (see `docs/YOUR_OWN_GAMES.md`), build Windows x86_64, then `vraid-gamebuilder package <folder> --title … --license … --source …` and `vraid-gamebuilder publish <output>`. Import the `manifest.json` in Settings → Developer access.
- **An open-source Unity VR game on GitHub:** Settings → Developer access → Build a game from GitHub. The Worker starts `.github/workflows/build-game.yml`, which builds and publishes it as Unverified (`docs/AUTOMATIC_BUILDS.md`). Or build it on your own PC with `vraid-gamebuilder build <github link>` (`docs/LOCAL_GAME_BUILDS.md`).
- **A Steam game (Unity Mono only):** add it to `backend/catalog/steam-games.json`, then run `node --import tsx backend/scripts/seed-steam-games.ts` and apply the SQL with Wrangler (`docs/STEAM_GAMES.md`).

Every new build starts **Unverified**. Test it with a headset, then mark it **Supported** in Developer access.

### Check a teammate's build before publishing
Always decompile and check the new `Assembly-CSharp.dll` (`tools/game-patches/dc`). Regressions found so far:
- web servers listening on all networks when the app launched the game;
- an in-headset panel changing the player's view;
- a moderator key left in scenes;
- the Unity 2020 pipe stub.

`tools/game-patches/vgpatch` re-applies the VGun fixes. Better: get the fixes into the teammate's source (section 13).

### Release a new app version
1. Change `<Version>` in `src/VRAIDetector.App/VRAIDetector.App.csproj`.
2. `scripts/fetch-media-runtime.sh` and `scripts/fetch-vc-redist.sh` once, then `LANG=en_US.UTF-8 scripts/build-release.sh`.
3. `python3 scripts/stage-website-release.py <version>`.
4. `cd backend && npm ci && npm test`, then `npx wrangler deploy`.
5. Check the website, `/v1/app-release` and a full download. Upload the files as a GitHub release `app-v<version>` too.

Details: `docs/UPDATES.md`. The website serves release files from `delivery-assets/release/` (not in Git), so **deploying the Worker without staging a release first removes the downloads.** If you only change Worker code, first rebuild `delivery-assets/release/` from the current release files. Download them from the `app-v<current version>` GitHub release into `artifacts/` and run step 3.

### Change the database
Add `backend/migrations/0004_<name>.sql`, test locally (`--local`), then `npx wrangler d1 migrations apply vr-ai-detector-catalog --remote`. Never edit an applied migration.

### Change a catalog entry directly
`npx wrangler d1 execute vr-ai-detector-catalog --remote --command "SELECT id, manifest FROM games"` reads it. To write, validate the manifest with `parseManifest` first (`backend/src/manifest.ts`) and use an `INSERT … ON CONFLICT(id) DO UPDATE` statement.

---

## 10. Game ↔ app protocol

- **Environment variables** the app sets when it launches a game: `VRAIDETECTOR_PIPE` (pipe name), `VRAIDETECTOR_TOKEN` (64 hex characters, fresh each launch), `VRAIDETECTOR_ADAPTER` (adapter id). A game started without them behaves exactly like the normal game.
- **Transport:** the game is the named-pipe *server*, the app the client. Messages are newline-delimited JSON (UTF-8).
- **Handshake:** app → `{"type":"hello","token":"…"}`; game → `{"type":"hello_ack","accepted":true}` after a constant-time token comparison.
- **Commands:** `{"type":"command","kind":"LockShot","value":"Wide"}`; kinds `SetStyle`, `LockShot`, `Automatic`, `SafeView`, `SetSmoothing`, `SetMinimumShotSeconds`.
- **Telemetry:** `{"type":"telemetry","data":{…}}` about 8 times a second (current shot, scene, frame rate, readiness…).
- **Security rules:**
  - anything a game serves on the network must listen on loopback only when the app launched it;
  - the director never changes the headset view;
  - nothing runs from catalog data (packages are data only, pinned by SHA-256).

Full description: `docs/GAME_INTEGRATION.md`.

---

## 11. Features and improvements by version

**Implemented features (0.4.12):**
- Game library with search, compatibility status and setup progress.
- Safe game download and setup with SHA-256 checks.
- Steam game support with add/remove director.
- Windowed 1280×720 launch.
- Keeps the PC and its display awake while a game, stream or recording runs.
- Automatic window capture.
- AI director control: shot lock, automatic mode, style, smoothing, minimum shot time, presets and live telemetry.
- Audio: game audio and microphone, filters.
- YouTube RTMPS streaming and local recording with automatic hardware encoder choice.
- Go-live pre-flight check.
- Headset page for Quest Link, SteamVR and Virtual Desktop, with an OpenXR headset check.
- Sessions history, synced with Sign in with Google.
- System health with Copy diagnostics.
- Log history.
- Crash report at the next start.
- Update check.
- Developer access: login, build from GitHub, import manifest, mark Supported/Unverified.
- Get started checklist.
- One-file installer that works offline.
- Developer kit with source, source dependencies and the Game Builder.

| Version | Date | Main changes |
|---|---|---|
| 0.1.0–0.1.1 | 16 Nov 2026 | First Windows release (then called "VR AI Detector"): app, embedded libobs, BepInEx director, catalog Worker, installer. |
| 0.2.0–0.3.1 | 18–19 Nov | Automatic game builds from GitHub; Steam games (from 0.3.0). |
| 0.4.0 | 19 Nov | Sign in with Google and synced session history; headset page; setup progress. |
| 0.4.1–0.4.3 | 20 Nov | Single installer download and developer kit; Steam store button and library refresh; new catalog address. |
| 0.4.4 | 20 Nov | Captures the game even if its director doesn't answer; clearer go-live blockers. |
| 0.4.5–0.4.6 | 20–21 Nov | libobs data path fix; libobs start-up errors in System health; Log history. |
| 0.4.7 | 22 Nov | Fixes from a three-reviewer code review: libobs paths, telemetry stall on Windows pipes, plugin 1.2.0, single version source. |
| 0.4.8 | 26 Nov | Diagnostic build: live review refresh, Copy diagnostics. |
| 0.4.9 | 26 Nov | Window capture instead of game capture, crash report, windowed games. |
| 0.4.10 | 27 Nov | `app.manifest`: fixes the app closing on every game launch. |
| 0.4.11 | 27 Nov | Director connects in the background with retries; Go live no longer waits for it. Win32 pipe fallback for Unity 2020 games; Game Builder refuses builds without it. |
| 0.4.12 | 10 Dec | Keeps Windows and the display awake during a game, stream or recording: the headset went black a few minutes into play when Windows turned the display off or slept (`MainWindow.KeepAwake.cs`). GitHub owner name updated in the Game Builder and Worker. |

Game updates: North Star 17cea55 (8 Dec, unchanged; director now favours the player's view, player-body fallback removed); VGun f1318bb (8 Dec, patched; three camera angles again) and First Hand 1c6c0bd (8 Dec, unchanged; its web viewer and moderator fixes are now in the teammate's source). Details of each change: `.features/` ledgers and `docs/reports/`.

---

## 12. Accounts, secrets and ownership transfer

**Never commit secrets.** `.private/` and `.dev.vars` are ignored. `scripts/verify-release.py` checks that releases contain none.

| Account / secret | Held where | Needed for |
|---|---|---|
| Cloudflare account (Worker `download`, D1 `vr-ai-detector-catalog`) | Project owner | Deploying the backend, database changes |
| Worker secrets: `CREATOR_USERNAME`, `CREATOR_PASSWORD_HASH`, pepper, `GOOGLE_CLIENT_SECRET`, builder token | Cloudflare (encrypted) | Developer login, Google sign-in, builds |
| GitHub `Arfin-Ifthekhar` and this repository | Project owner | Code, releases, Actions |
| Actions secrets: `UNITY_EMAIL`, `UNITY_PASSWORD`, `UNITY_LICENSE`, `VRAID_BUILDER_TOKEN`; variable `VRAID_SITE` | GitHub repository settings | Automatic builds (use a dedicated Unity account) |
| Google Cloud project `vr-ai-director` (OAuth client "VR AI Director app") | Project owner | Sign in with Google |
| Developer login for the app's Developer access | Owner sets it with `npm run set-developer-login` | Adding games, builds |

**To take over:**
1. Ask the owner to add you as a collaborator on this repository, or to transfer it (download links keep working through GitHub's redirect).
2. Ask for access to the Cloudflare account and the Google Cloud project, or create your own and follow `docs/BACKEND.md` and `docs/GOOGLE_SIGN_IN.md`.
3. If you deploy your own Worker, change its URL in `src/VRAIDetector.App/appsettings.json` and `AppBootstrap.cs` and ship a new app version.
4. Set your own developer login (`npm run set-developer-login`) and build-service secrets (`npm run setup-build-service -- <owner/repo>`).

---

## 13. Known issues and suggested next steps

**Must do first**
1. **Headset test on Windows** with 0.4.12 (play for at least 15 minutes without touching the PC, to confirm the black-screen fix): VGun f1318bb, North Star 17cea55, First Hand 1c6c0bd. For each, check:
   - the director connects;
   - the stream reaches YouTube at 720p30;
   - the headset view is unchanged.

   Set any game that fails back to Unverified.
2. **Get the fixes into the teammates' game source**, so builds stop needing binary patches:
   - **VGun:** use the current `VRAIDirectorLink.cs` (with `VRAIDirectorPipe`); `BroadcastServer` on `IPAddress.Loopback` when `VRAIDETECTOR_PIPE` is set; `AIPanel` hidden then.
   - **North Star:** web viewer (port 8090) listens on all networks, even when launched by the app (009bd0e and 17cea55 are unpatched; `tools/game-patches/nspatch` or a source fix to `IPAddress.Loopback` when `VRAIDETECTOR_PIPE` is set would close it).
   - **First Hand:** done in the 8 Dec build (web viewer on localhost unless `FIRSTHAND_ALLOW_LAN=1`; moderator key only from `FIRSTHAND_MOD_KEY` or `mod_key.txt`). Its `FrameDiagnostics` writes a per-frame CSV to `Sessions/` on every run unless `FIRSTHAND_FRAME_DIAG=0`; consider turning it off for release builds.
3. Done in 0.4.12: the Game Builder, Worker (`BUILDS_REPO`) and `docs/LOCAL_GAME_BUILDS.md` now use `Arfin-Ifthekhar/vr-ai-director-builds`.

**Known limitations**
- `LocalLatencyMs` (game event → preview delay) is not measured; the 500 ms target is unverified.
- Only Unity **Mono** games are supported; IL2CPP games (`GameAssembly.dll`) are refused.
- The six Steam games have never been tested with a headset.
- OBS logs "no UI task handler" errors at start-up on Windows (harmless so far, not investigated).
- The website stores release files as Worker static assets in 20 MiB parts. Moving downloads to Cloudflare R2 is planned but needs R2 to be switched on in the Cloudflare account first.
- Free Cloudflare plan limits apply to the Worker and D1.

**Ideas for next semester**
- Measure the end-to-end delay and show it on System health.
- Twitch and other RTMP destinations; YouTube broadcast creation through the YouTube Data API (a plan is in `.features/google-sign-in-and-youtube-live-setup.md`).
- A learned director (the ML work in `archive/04-autodirector-ml-training`) instead of the hand-tuned scores.
- IL2CPP support.
- Automated Windows UI tests on a Windows CI runner.

---

## 14. Project history and the archive folder

The project started as **AutoDirector**, a Unity package with rule-based and learned shot selection tested on a Karting game, and became VR AI Director, a stand-alone streaming app, in November 2026. `archive/` keeps that earlier work (source, documents and small data only; videos, APKs and Unity Library folders are left out):

| Folder | What it is |
|---|---|
| `archive/01-project-plan` | Gantt chart and task list. |
| `archive/02-week3-4-angle-scorer` | Weeks 3–4: camera angle quality features and scorer (Python) with results. |
| `archive/03-autodirector-unity-package` | The original AutoDirector Unity package (`com.capstone.autodirector`): cameras, rule-based and learned director, MJPEG web streaming, telemetry, Karting and North Star samples. |
| `archive/04-autodirector-ml-training` | Python training and evaluation of the learned director (`train.py`, `evaluate.py`, inter-rater `kappa.py`). |
| `archive/05-karting-integration` | Changes made to Unity's Karting Microgame (the template itself is Unity's and is not included). |
| `archive/06-pilot-data-2026-10-13` | Pilot telemetry sessions and the trained model report. |
| `archive/07-assignment3` | Assignment 3: dashboard test, director evaluation, report. |
| `archive/08-planb-quest3-standalone` | Plan B: a stand-alone Quest 3 build with in-headset streaming (APK not included). |
| `archive/09-early-docs` | Early runbooks, demo plan, status notes and tutorials. |

The design concept for the app is in `docs/design/prism-ui/` and the revised proposal in `docs/proposal/`.

---

## 15. Glossary

| Term | Meaning |
|---|---|
| Program camera / spectator view | The camera the director shows to viewers (not the headset view). |
| Adapter | Game-specific code or profile that tells the director where the player's head is and which events happen. |
| Manifest | JSON describing one game build in the library: download URL, SHA-256 values, executable, engine, integration, compatibility. |
| Supported / Unverified / Unsupported | Library status: tested with a headset / not tested yet / known not to work. |
| Mono / IL2CPP | Unity's two scripting backends; only Mono is supported. |
| libobs | The core library of OBS Studio, embedded in the app. |
| Worker / D1 | Cloudflare's serverless functions and SQLite database. |
| Game Builder | `vraid-gamebuilder.exe`, the command-line tool for building and packaging games. |
| Developer kit | Download with the source, source dependencies, Game Builder and checksums. |

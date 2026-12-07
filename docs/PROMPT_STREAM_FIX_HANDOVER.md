# Handover prompt: the video engine won't start, so VR AI Director can't go live

Paste everything inside the box into the other model. Give it the `VRAIDetector` folder, but **leave out `.private/`**, because it holds Cloudflare secrets. You can also leave out `artifacts/` (6.8 GB of old builds), `backend/node_modules/` and `.tools/` to make it smaller; the prompt explains how to get the .NET SDK again.

````text
# Your task
Fix the bug that stops **VR AI Director** from streaming to YouTube on my Windows laptop, and prove the fix with evidence from that laptop. The app launches a VR game, captures its window, and streams it to YouTube over RTMPS. It never gets that far, because its built-in video engine fails to start:

> System health → Diagnostics: **"D3D11 video initialization failed (libobs code -1)"**. Everything after that fails too: no preview, "No captured frames", no audio devices, no encoder, "Can't go live yet: video engine not ready".

"Done" means all of these happened **on the laptop**: System health shows the engine running with a hardware H.264 encoder (e.g. "NVIDIA NVENC"); a launched VR game shows in the Studio preview; and **Broadcast → Review & go live** reaches YouTube Live Control Room as "receiving data" for at least 2 minutes. Until then the bug isn't fixed, whatever the tests say.

Work in this order and don't skip ahead: **evidence → cause → fix → proof**. Earlier attempts failed because the cause was guessed from code without the laptop's own log (details below). Don't add a fourth guess.

# The machine
- Windows 11 x64 **laptop with Intel integrated graphics and an NVIDIA GPU** (hybrid / Optimus). The exact models and driver versions are unknown. Ask me for them, or get them yourself (`dxdiag /t dxdiag.txt`, `nvidia-smi`).
- The headset is a Meta Quest over Quest Link (PC VR). The games run on the NVIDIA GPU.
- Installed app: **0.4.7** (from https://download.vr-ai-director.workers.dev). The app's data folder is `%LOCALAPPDATA%\VR AI Detector\`, and its log is `logs\app-log.txt` there (also under **Settings → Log history → Copy log**). The stream key is redacted in that log.

# The code (the folder I gave you)
C# / .NET 10 (`global.json` pins SDK 10.0.404) with an Avalonia 11.3 UI. The video engine is **libobs from OBS Studio 33.0.1** (pinned portable build; see `runtime/media-runtime/RUNTIME_SOURCE.txt` and `docs/MEDIA_IMPLEMENTATION.md`), loaded in-process through P/Invoke. No OBS UI is involved.
- `src/VRAIDetector.Media/EmbeddedMediaEngine.cs`: everything about the engine.
  - `InitializeAsync` (around line 57): the required-file check, log handler, `StartVideoOnBestAdapter`, `obs_reset_audio`, module loading (win-capture, win-wasapi, obs-ffmpeg, obs-nvenc, obs-outputs, rtmp-services, obs-filters, obs-qsv11), the scene, then the encoders.
  - `StartVideoOnBestAdapter` (around line 727): `obs_startup` → `obs_add_data_path` → `obs_reset_video` with the D3D11 `VideoInfo`.
  - `NativeLog` (around line 698): the libobs log hook. During start-up it keeps **only errors and warnings (level ≤ 200)**, at most 40 lines, of which System health shows the last 6.
  - `SetCaptureTargetAsync`: `game_capture` in window mode on the game's window. `StartStreamingAsync`: `rtmp_custom` + `rtmp_output`.
- `src/VRAIDetector.Media/NativeObs.cs`: the P/Invoke declarations and struct layouts, checked against the 33.0.1 headers.
- `src/VRAIDetector.Media/GraphicsAdapters.cs`: **new and unreleased** (see the history).
- `src/VRAIDetector.Media/HardwareEncoderSelection.cs`: picks NVENC / AMF / QSV.
- `runtime/media-runtime/`: the libobs files that ship with the app (bin/64bit, core/<module>, data/libobs effects). Setup copies `bin/64bit/*` beside `VRAIDetector.exe` as well.
- Tests are in `tests/` (xUnit). The release build is `scripts/build-release.sh` (it runs on macOS, cross-publishes win-x64 and builds an NSIS installer; the version lives only in `src/VRAIDetector.App/VRAIDetector.App.csproj`).
- `.features/` has dated notes on every earlier change, especially `libobs-data-path.md`, `libobs-startup-log.md` and `code-review-2026-11-21.md`. Read them before you change anything.

# What has been tried (none of it was ever confirmed on Windows)
| Version | Change | Result on the laptop |
|---|---|---|
| 0.4.4 | The app waits 60 s for the game's director instead of 20 s, captures the window even without the director, and the go-live message now names what's missing | The message changed to "video engine not ready", which revealed the real problem |
| 0.4.5 | The libobs data path gets a trailing separator (libobs builds `path + "default.effect"`) | Still -1 |
| 0.4.6 | Start-up errors and warnings from libobs are appended to the message as "libobs reported: …" | Not checked: I never sent the full message from this version |
| 0.4.7 | All paths given to libobs use `/`. libobs finds an effect's folder with `strrchr(file, '/')` (`util/cf-lexer.c`), so `#include "color.effect"` failed, `default.effect` was NULL, and `obs_init_graphics` returned -1 **without logging anything**. A reviewer reproduced this with libobs's own code | Still "video engine not ready". **The exact text, and whether it had a "libobs reported:" part, was never collected** |
| unreleased (0.4.8 in the source) | Lists the graphics cards through DXGI, tries the card with the most video memory first (NVIDIA on this laptop), calls `obs_shutdown` and tries the next card if one fails, and logs every attempt | Never built or run on Windows |

Treat the unreleased change as a hypothesis, not a fix. Also check it: is it safe to call `obs_startup` again in the same process after `obs_shutdown` in 33.0.1 (global state, the module path list, the log handler)? Is the `AdapterDesc1` struct layout right, and does it use the right vtable slots?

# What we don't know (find out first)
1. **What libobs actually says on the laptop.** The app keeps only warnings and errors, and some -1 paths log nothing. The INFO lines show how far it got ("Loading up D3D11 on adapter …", "D3D11 loaded successfully, feature level …", shader or effect errors, "Failed to create D3D11 device"), and the app throws them away.
2. **Which -1 path it is.** In 33.0.1, `obs_reset_video` returns `OBS_VIDEO_FAIL` (-1) from several places: graphics device creation (`gs_create`, D3D11 device or swap-chain support), loading the default and conversion effects in `obs_init_graphics`, GPU conversion or texture set-up for NV12, and `video_output_open` / mix creation in `obs_init_video`. Read the pinned source (`OBS-Studio-33.0.1-Sources.tar.gz`, linked in `RUNTIME_SOURCE.txt`) and list each -1 path with whether it logs.
3. **Whether stock OBS works on this laptop.** If OBS Studio 33.0.1 (the same portable zip) starts and records on this laptop, the fault is in our integration. If it fails the same way, the cause is the laptop's GPU or driver set-up, and OBS's own log will name it.

# Plan
## Step 1: get real evidence (do this before changing any engine logic)
a. Ask me for these, and wait for them:
   - the full System health → Diagnostics text from 0.4.7;
   - **Settings → Log history → Copy log**;
   - `dxdiag` output (GPU models, driver versions, which display each GPU drives);
   - whether **Settings → System → Display → Graphics** has a per-app GPU preference for VR AI Director.
b. Ask me to run stock **OBS Studio 33.0.1 portable** on the laptop once, and send its log from `config\obs-studio\logs\` inside the portable folder (Help → Log Files). Ask for one run with OBS set to "High performance" (NVIDIA) and one with "Power saving" (Intel) in Windows Graphics settings.
c. If the information from (a) can't explain the failure, add diagnostics to the app **first**, as a separate small change:
   - during start-up, write **every** libobs log line (all levels, including INFO and DEBUG) to `logs\libobs-startup.txt` in the app's data folder, still passed through `Scrub()`;
   - log each step of `InitializeAsync` with its result (the adapter list, each `obs_reset_video` code, `obs_reset_audio`, each module open/init, encoder probes);
   - give System health a **Copy diagnostics** button, if there isn't one, that copies that file plus the adapter list.

   Build an installer for me to test on the laptop (step 4 says how). Don't publish it.

## Step 2: find the cause from that evidence
State the cause as "libobs line X / return path Y shows Z". Check it against the 33.0.1 source. Leads worth checking, in rough order. Each one needs evidence before you act on it.
- **Adapter choice on a hybrid laptop.** Is device creation failing on the Intel adapter, or on NVIDIA when the window's display is connected to Intel? Also, does a Windows per-app GPU preference change which adapter DXGI lists first?
- **Effects still not loading.** Compare the exact paths libobs opens (with the full log) against the installed folder: `media-runtime\data\libobs\*.effect`, including `#include`d files. Check folder names with spaces or non-ASCII characters (`Program Files`, a user name).
- **NV12 / GPU conversion** isn't supported on the chosen adapter or feature level. Try `GpuConversion=false` or a different `OutputFormat` **only as a diagnostic**, and compare with OBS's defaults.
- **Native dependencies:** a missing VC++ runtime, `d3dcompiler_47.dll`, `libobs-winrt.dll` or `w32-pthreads.dll` next to the exe. Native-load errors already produce a different message, so this is less likely.
- **Struct / ABI mismatch** in `NativeObs.VideoInfo` against `obs_video_info` in 33.0.1 (field order, `bool` marshalling, `enum` sizes). One wrong field (e.g. `Adapter`, `GpuConversion`) can make every call fail.
- **Process conditions:** running under Remote Desktop or with no display attached, and the app's DPI or GPU affinity.

## Step 3: fix the cause, then keep going until it streams
Engine start-up is only the first gate. Once it starts, check each later stage on the laptop, using the same evidence-first approach:
1. System health names a hardware encoder. NVENC on NVIDIA needs the engine on the NVIDIA adapter; QSV is the fallback on Intel.
2. **game_capture** of the VR game's window shows frames in the preview. On hybrid laptops, OBS game capture only works when OBS and the game use the same GPU. VR games run on NVIDIA. If game capture stays black, find out why from the log, and only then consider a `window_capture` (WGC) fallback, checking its effect on the frame rate.
3. Game audio and the microphone show levels.
4. RTMPS to YouTube (`rtmps://a.rtmps.youtube.com/live2` with my stream key) connects, and YouTube Live Control Room shows "receiving data". Ask me to paste the stream key into the app myself; **never ask me to send it to you, and never log it**.

## Step 4: build and hand over
- Get the SDK if `.tools/dotnet` is missing: run Microsoft's official script (https://dot.net/v1/dotnet-install.sh) with `--version 10.0.404 --install-dir .tools/dotnet`.
- Run the tests: `./.tools/dotnet/dotnet test VRAIDetector.slnx`. All must pass. Add a test for your fix that **fails without it**. Mock or isolate anything that needs Windows, and say clearly what only the laptop can prove.
- Build a test installer: raise the version in `VRAIDetector.App.csproj` (0.4.8 or later), then run `scripts/build-release.sh`. It needs makensis and `LC_ALL=en_US.UTF-8` (the script sets it). The installer lands under `artifacts/`. Give me the installer path and its SHA-256, and I'll copy it to the laptop.
- **Don't deploy or publish** (no Cloudflare / wrangler, no website, no GitHub releases, no catalog changes). Publishing is my call, after the laptop test passes.

# Rules
- Don't type, ask for, print or store my passwords, the developer login, the Google client secret or the YouTube stream key. Leave `.private/` and the backend's secrets alone. Keep `Scrub()` on every log path, and never pass the stream key on a command line or into a file.
- Keep the libobs path rules: forward slashes everywhere, and the data path ends in `/`. There are tests for both; don't weaken them.
- Don't change the pinned OBS version, and don't drop files from `runtime/media-runtime` without evidence. If you need a different OBS version, explain why and ask first. The runtime is GPL-2.0 with a pinned source bundle (`docs/MEDIA_IMPLEMENTATION.md`), so a version change touches licensing too.
- Keep changes small and in the media layer unless the evidence points elsewhere. Don't refactor unrelated code.
- Don't call something fixed, working or verified unless you ran it or saw the laptop's output. Use three labels: **ran / saw**, **expected but not run**, **unknown**.
- When you're blocked on me (a log, a test run, a hardware detail), ask one clear question with the exact steps I should do on the laptop, and stop until I answer.

# Report each round in this shape
1. **Evidence:** what the laptop logs and tests showed, quoted.
2. **Cause:** the libobs code path and line, or "not yet known" with what's missing.
3. **Change:** files and functions, and why.
4. **Tests:** the commands and their output; which new test fails without the fix.
5. **For me to do on the laptop:** numbered steps, plus exactly what to send back.
6. **Still unproven.**
````

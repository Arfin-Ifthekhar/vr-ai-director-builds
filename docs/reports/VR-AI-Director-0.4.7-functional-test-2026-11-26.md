# VR AI Director 0.4.7 functional test

26 November 2026 · Windows x64 release · End-to-end result **incomplete**

The public installer and both downloadable games passed through export on the Mac. The first failure reported on the Windows laptop is built-in video initialization. There is no successful laptop capture or YouTube ingest result for this run. I also reproduced a separate Broadcast review bug and found two problems reproducing the published release from the Developer Kit source.

## 1. Evidence

**Ran / saw** identifies a test or artifact I examined directly. **Expected but not run** identifies a hardware or service test I could not execute. **Unknown** identifies an outcome the available evidence cannot establish.

| Stage | Evidence and result |
|---|---|
| Website → installer | **Ran / saw.** The public Windows download and release API pointed to 0.4.7. The full download returned HTTP 200 and 73,013,894 bytes. SHA-256 matched both the API and published checksum list: `943ce92a3e6f112cca481c3d6c56abb65c4c172f1d21dda3d8b1c0bac28b97a4`. |
| Installer contents | **Ran / saw.** 7-Zip tested all 378 members and extracted the x64 Windows application. The packaged Microsoft runtime installer matched its pin. The media audit found all 93 declared libobs entry points, checked 28 native x64 binaries and verified app-local helper copies. All 11 effect filenames referenced by pinned OBS graphics startup and both include targets found in the shipped effect files were present. |
| Windows setup → first launch | **Expected but not run.** The test host was an Apple silicon Mac. I had no connected session on the Intel/NVIDIA Windows laptop. Your earlier report establishes that you could open 0.4.7 and reach Diagnostics there. Fresh setup, prerequisite execution and upgrade on that machine remain unobserved in this run. |
| First-run library and update check | **Ran / saw.** With a fresh temporary profile, the managed service DLLs extracted from the downloaded installer returned eight live catalog entries with `cached=False`. The updater reported 0.4.7 as current and offered it to a simulated 0.4.6 client. |
| Download → director → export | **Ran / saw.** Using the shipped preparation service, VGun and North Star each passed download, archive verification, extraction, executable verification and export. A fresh service reopened both prepared records. The executable hashes were `d6e261ce75f2a4475c399f5d48b57648a923c2e82e6ebd9cb02cde623b125100` for VGun and `275384d3e9b4a1ebfce9557bcee9e076960ab2ad2e95bc709ab3e82b8aa6b15a` for North Star. Both came with a built-in director. |
| Add a director to a Steam game | **Ran / saw.** Both shared integration downloads matched their catalog hashes and size limits. The released preparation service returned “Only supported games can be prepared.” for every one of the six Steam entries under ordinary-player permissions. All six are cataloged as Unverified. This is a product limitation for players expecting eight playable entries. Installation into an actual Steam game and operation inside that game are **unknown**. |
| Game launch → Quest Link → director connection | **Ran / saw.** Both attempts reached the real launch service, which returned “Prepared Unity Mono games launch on Windows.” **Expected but not run** on the target laptop. Neither game was played in this run. Both Supported catalog entries also carry the developer note “Not yet tested with a headset.” |
| D3D11, encoder, preview and audio | **Unknown** on the laptop in this run. Your reported first failure is “D3D11 video initialization failed (libobs code -1)”. In the release, a nonzero video-reset return exits initialization before audio reset, module loading and encoder selection. Empty devices, no encoder and no picture are consistent with that one failure. |
| Broadcast → Review & go live | **Ran / saw** in the release UI with simulated media events. When capture was lost with the review open, the application state changed to unavailable but the dialog still displayed **“Captured frames ready.”** The post-review action separately rechecks readiness. |
| RTMPS → YouTube → stop | **Expected but not run.** No laptop broadcast, Control Room receipt, viewer playback, audio-level reading, stream-stop observation or local latency measurement was available. |

[Public distribution page](https://download.vr-ai-director.workers.dev/) · [Release API](https://download.vr-ai-director.workers.dev/v1/app-release) · [Player catalog](https://download.vr-ai-director.workers.dev/v1/catalog?features=steam)

## 2. Cause and functional findings

1. **Laptop streaming blocker — cause unknown.** The 0.4.7 return code alone does not identify an adapter, missing file, driver failure or failed texture allocation. The release also discards INFO and DEBUG startup messages. Its diagnostic summary takes the last six of the first forty retained warning/error lines. The stock OBS comparison and the laptop's exact app output are missing.
2. **Stale preview status — reproduced.** Open Broadcast review with a ready preview, deliver a capture-loss event, and keep the dialog open. The production statistics handler consumes the new state. The dialog constructs the preview row once and updates the encoder row and action button separately. The failing assertion recorded `PreviewReady=False, review still shows 'Captured frames ready'=True, shows 'No captured frames'=False.` A user could reasonably rely on that label to check the picture before broadcasting. This check used a real Avalonia dialog and simulated media events.
3. **Source package omits test/build inputs — reproduced.** A clean extraction of the 0.4.7 source ZIP produced eleven missing-effect failures and three Game Builder failures. The source project embeds a Unity director package from `build-service/unity-package/com.vraidirector.director`, which is absent from that ZIP. Providing the installer’s effect files and the workspace’s Unity package in a temporary copy cleared all fourteen failures. The Windows player installer itself contains the effects. This finding affects developers rebuilding or testing from the archive.
4. **Source kit carries outdated backend release metadata — reproduced.** Its `backend/release.json` and `backend/src/release-files.json` point to **0.4.6**. Testing that code with the staged 0.4.7 download assets produced five distribution-test failures. The working backend and live update endpoint both identify 0.4.7. Someone using the kit to reconstruct the published backend would get different release behavior.

### What pinned libobs 33.0.1 can report

The following are code paths I inspected, not diagnoses of the laptop. Line numbers refer to the pinned OBS source archive. The logging column describes the return site and relevant underlying messages. [Pinned OBS sources](https://github.com/obsproject/obs-studio/releases/download/33.0.1/OBS-Studio-33.0.1-Sources.tar.gz)

| Path in `libobs/obs.c` | Evidence available at this path |
|---|---|
| `obs_reset_video`, line 1529 | No active OBS context returns −1 directly, without a log at the return site. |
| `obs_init_graphics`, line 499 | A general `gs_create` error maps to −1. Module-not-found and unsupported-device codes have separate mappings. The D3D11 backend emits adapter and successful feature-level messages at INFO. |
| `obs_init_graphics`, line 580 | A required effect, transparent texture or point sampler can be null. The final combined check emits no message identifying the null item. A missing data file can produce its own error earlier. |
| `obs_init_video_mix`, lines 639–653 | Output open can log “Could not open video output” or “Invalid video parameters specified”. The canvas wrapper reduces mix creation failure to a boolean, so even an inner specific error can surface as −1. GPU encoder mutex, conversion and texture failures have no dedicated message at those return sites. NV12 availability is logged at INFO. |
| `obs_init_video`, lines 701–712 and 724 | Mutex setup, main canvas mix reset, restoration of additional canvases or graphics thread creation can each fail. Additional canvas restoration logs the failed canvas name. The other outer return sites emit no identifying error. |

The INFO message beginning “video settings reset” comes **after** successful graphics initialization and **before** video mix startup. Seeing it in a complete log of the failed attempt would narrow the search. Its absence in 0.4.7’s filtered diagnostics has no such meaning.

### Check of the unreleased adapter retry

The declared adapter structure matched the Windows x64 layout in the cross-target compiler check (312 bytes, flags at offset 304). The shipped video structure matched the pinned declaration (56 bytes, adapter at 36, GPU conversion at 40). The method slots in the retry code match Microsoft’s header, with `EnumAdapters1` at 12, `GetDesc1` at 10 and `Release` at 2. Actual enumeration and adapter order on the laptop are **unknown**. [Microsoft DXGI header](https://raw.githubusercontent.com/microsoft/win32metadata/main/generation/WinSDK/RecompiledIdlHeaders/shared/dxgi.h)

The pinned shutdown frees per-context module search paths and clears the global OBS context pointer, which allows startup past its “already started” check. The separately registered core data-path list and the installed log callback persist across shutdown. The unreleased loop adds the same data path on every attempt without removing it. Its managed log delegate remains held across attempts and the app restores the prior handler on final cleanup. The source therefore gives a concrete reason to avoid treating shutdown as a complete process reset. Safe repeated startup after this particular hardware failure is **unknown**. The retry was neither installed nor used for the public-release test.

## 3. Change

This was a report-only run. Product code, installer, catalog and deployment received no changes. The extra failing UI test and the test harness ran in a disposable source copy.

## 4. Tests

| Execution | Observed output |
|---|---|
| `curl -fL` installer download, `shasum -a 256`, `7zz t` | HTTP 200, SHA-256 matched, “Everything is Ok”. |
| `dotnet run --project harness/Journey.csproj` against the installed DLLs | Two fresh downloads and two successful exports, both rediscovered by a fresh preparation service. |
| `dotnet test VRAIDetector.slnx`, SDK 10.0.404, isolated source ZIP | 252 passed, 14 failed, 1 skipped. The account fixture was offline for this run. |
| Same release suite with runtime and Unity package supplied, local account test server active | **267 passed** across UI (46), media (42), game integration (80), services (80) and Game Builder (19). The account server simulated Google. Some native tests have platform guards. |
| Additional test of capture loss during Broadcast review | **1 failed** on the expected refreshed status. This is the separate UI reproduction described above. |
| `node --import tsx --test tests/*.test.ts` in the extracted backend | Without release assets, 51 passed and 2 failed, including a suite failing to load. With 0.4.7 assets, 52 passed and 5 failed on release metadata. The workspace backend with its matching bundle/assets passed **57 of 57**. All backend tests used local fixtures. |

The evidence ZIP includes the public release identity, game journey output, native layout and dependency checks, suite summaries, and the UI reproducer.

## 5. For the laptop owner

1. At the physical laptop, open installed 0.4.7, reproduce once and copy the entire **System health → Diagnostics** message. Use **Settings → Log history → Copy log** to save `app-log.txt`. The file also lives under `%LOCALAPPDATA%\VR AI Detector\logs\`.
2. Press **Win+R**, run `dxdiag`, wait, and choose **Save All Information** to create `DxDiag.txt`. In **Settings → System → Display → Graphics**, note VR AI Director’s current GPU setting, including if there is no entry. Keep the app setting as found.
3. Unzip stock OBS 33.0.1 into Downloads. Create an empty `portable_mode.txt` beside its `bin` folder. In Windows Graphics settings, add the extracted `bin\64bit\obs64.exe`. With **High performance** selected, start OBS, add a Color Source and try a ten-second local recording. Close OBS. Copy the newest `config\obs-studio\logs\` file to `OBS-NVIDIA.txt`. Repeat with **Power saving**, saving `OBS-Intel.txt`. Keep the exact error and any log if a run fails. [Pinned Windows ZIP](https://github.com/obsproject/obs-studio/releases/download/33.0.1/OBS-Studio-33.0.1-Windows-x64.zip) · [Portable-mode instructions](https://obsproject.com/kb/portable-mode)
4. Send the Diagnostics text, app log, DxDiag, the app's original GPU preference, the two OBS logs and each recording outcome. No stream key is needed for this round.

## 6. Still unproven

After the video engine starts on the laptop, the remaining acceptance run is to launch a real Quest Link game, see moving gameplay and a director shot change in Studio, verify the named hardware H.264 encoder, and see game and microphone levels separately. Enter the stream key locally in the app. Use **Broadcast → Review & go live** with an unlisted test broadcast and retain Control Room evidence of uninterrupted **receiving data for at least 120 seconds**, including 720p30 video and audible audio. End the stream and verify it stops cleanly. The local ≤500 ms requirement needs a separate synchronized game-event-to-presented-preview measurement. A frame-rate readout or YouTube viewer delay cannot establish that result.


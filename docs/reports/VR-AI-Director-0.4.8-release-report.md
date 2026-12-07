# VR AI Director 0.4.8 — diagnostic release

Published 26 November 2026 (Korea). Cloudflare deployment `98db9323-b8b7-4cb2-9ad3-9547a469b876`.

[Distribution site](https://download.vr-ai-director.workers.dev/) · [Windows installer](https://download.vr-ai-director.workers.dev/downloads/VR-AI-Director-Setup-0.4.8.exe) · [Developer Kit](https://download.vr-ai-director.workers.dev/downloads/VR-AI-Director-DeveloperKit-0.4.8.zip)

## 1. Evidence — ran / saw

The 0.4.7 Broadcast review kept displaying “Captured frames ready” after the media statistics changed to unavailable. The headless UI reproducer failed on the previous behavior. A clean 0.4.7 source kit also lacked test/build inputs and named a previous backend release.

## 2. Cause

The review dialog constructed its preview status once. The old packaging scripts omitted the libobs effects and Unity integration inputs and captured the backend metadata before staging the new release. The cause of the laptop's reported D3D11 code −1 remains **unknown**.

## 3. Changes

- Broadcast review refreshes capture status, director readiness, and local-delay information while open. Capture recovery and reopening use the current state.
- System health includes **Copy diagnostics**. A startup-only file contains the adapters, libobs messages across severity levels, initialization steps and results, including encoder probes when startup reaches them. It is written under `%LOCALAPPDATA%\VR AI Detector\logs\libobs-startup.txt`. The diagnostic build uses the original single adapter-0 video reset. DXGI enumeration records evidence for troubleshooting.
- The source kit includes pinned effects, the Unity director package, the link source used by the builder and tests, and integration archives. The archived project identifies this version and documents how to regenerate exact distribution metadata from the release artifacts. A fresh checkout can create its output directory when rebuilding Game Builder.
- The public site labels this version a diagnostic build and explains its Windows hardware verification status.

## 4. Tests — ran / saw

| Check | Result |
|---|---|
| Released-source `dotnet test VRAIDetector.slnx` using SDK 10.0.404 and a local simulated account server | 280 passed, 0 failed, 0 skipped. Includes the capture-loss regression. |
| Fresh Developer Kit extraction → stage → backend suite | TypeScript check passed. 57 backend tests passed. |
| Installer integrity | NSIS extraction passed. The native audit located 94 declared libobs exports and checked 28 x64 binaries. |
| Game preparation with DLLs extracted from the 0.4.8 installer | The live catalog loaded all eight entries. VGun and North Star downloaded, verified, exported and reopened with the declared executable hashes. |
| Public distribution | Page showed the diagnostic notice. The API advertised 0.4.8. An update check using the actual 0.4.7 service DLL accepted the installer URL and checksum. The eight live catalog manifests compared equal before and after deployment. |
| Published artifacts | All three full downloads matched their locally tested counterparts and the public SHA-256 list. |

```text
VR-AI-Director-Setup-0.4.8.exe 73020255 7511d030d50fda8d6817e4f52db59a45a6aecea9fe45ca42f3dfd017e0ada592
VR-AI-Director-DeveloperKit-0.4.8.zip 309627597 837fe6b6ef3d59c338fa65715ed471c059739e299a7b8c00a6a2fcf74c3dbbd2
VR-AI-Director-GameBuilder-win-x64.zip 32231911 1b55b6995483c2ad7586806ecd2429caa06d28c9f334386b6c243ade7a0385a4
Production download page, diagnostic notice, checksums and release API verified.
```

## 5. On the laptop — expected but not run

Install the Windows build. **System health → Copy diagnostics** exports the trace for the current startup along with the health messages. A successful hardware acceptance run also needs a named hardware H.264 encoder, moving gameplay, separate game/microphone levels, and YouTube Live Control Room receiving the test broadcast continuously for at least two minutes.

## 6. Still unproven

Windows setup and D3D11 startup on this laptop, headset and game capture, actual hardware compression, audio, 720p30 delivery, the maximum 500 ms local preview delay, and sustained YouTube ingest remain unverified. The user authorized distribution specifically as a diagnostic build.

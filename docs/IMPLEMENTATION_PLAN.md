# VR AI Director — implementation and acceptance plan

## Product contract

Build a Windows 11 x64 desktop application from the Mac workspace. Users select a supported game, download or select its original archive, automatically prepare the director integration, export a ready-to-run folder, then play and stream. Game support is explicit and versioned. An unverified game is never advertised as working simply because it has a download URL.

The app owns its capture, audio, preview, encoding and RTMPS controls. It embeds libobs and its required native modules; it never asks the user to install OBS, configure scenes, or establish an OBS WebSocket connection. Internal components may be isolated for reliability, but remain part of one installed product.

Minimum media contract: native 1280×720, 30 distinct frames/sec, local game-event-to-preview delay ≤500 ms. YouTube viewer delay is permitted. Performance figures are measurements only when collected on Windows hardware; the Mac build will not fabricate them.

The approved visual language is light only, pearl glass surfaces at 40% transparency, black regular accents, red live/warning/destructive accents, fully opaque text, and reduced-transparency accessibility support. The prototype is a design reference, not application logic.

Creator functionality is Settings → Creator access → login → Add game. No other creator-management features are requested. Shared catalog authorization is enforced by the server; no creator password or deployment secret ships inside the desktop application.

## Architecture

- C#/.NET 10 desktop and local services, Avalonia GPU-rendered UI. Separate core contracts from platform implementations.
- C# game preparation services: validated manifests, HTTPS downloads, SHA-256 verification, safe archive extraction, transactional staging, export manifest, launch supervision and cancellation.
- Unity-compatible C# director plugin: per-game adapter contract, one selected program render, four candidate poses, scene recovery, shot selection/hysteresis, authenticated local commands and real telemetry. Runtime plugin preparation does not require Unity Editor.
- Embedded libobs through a native API wrapper: source/scene ownership, D3D11 render/capture, application/game audio plus microphone, automatic NVIDIA NVENC / AMD AMF / Intel Quick Sync H.264 selection, AAC, recording and RTMPS, native preview integration, bounded stop and resource cleanup.
- A small Cloudflare Worker + D1 catalog backend for creator authentication and adding games. Optional R2 for app/plugin files; original games remain at original download sources. Offline local catalog reading is possible. Publishing requires the user's Cloudflare account, so deployment is separately documented if credentials are unavailable.
- Self-contained Windows x64 publish with all runtime libraries and native media dependencies; no Windows .NET installation prerequisite. Include third-party notices and matching license/source references.

## Repository and ownership

`src/VRAIDetector.Core` — orchestrator owns contracts and shared validation.

`src/VRAIDetector.App` — UI agent owns Avalonia views, view models, dialogs, preview host and navigation.

`src/VRAIDetector.Media` — media agent owns native libobs integration, device enumeration, capture/output configuration, diagnostics and media tests.

`src/VRAIDetector.GameIntegration`, `plugins/`, `tests/VRAIDetector.GameIntegration.Tests` — game agent owns download/preparation/export, launch/director protocol and runtime plugin.

`src/VRAIDetector.Services`, `backend/`, `scripts/`, release packaging and cross-component tests — orchestrator owns catalog/auth/settings/session orchestration, Cloudflare backend, composition, integration and release review.

Agents must not overwrite another owner's files without coordination. Use only actual dependencies, no placeholder success paths or simulated live telemetry in production screens. Design-time examples must be visibly labeled and unable to initiate a false live state.

## Stage 1: establish build and interfaces

1. Install a task-local .NET 10 SDK and pin package versions.
2. Create the shared DTOs and interfaces before parallel implementation.
3. Inspect existing director code; reuse sound components but replace the four-full-render and 20 FPS fallback behavior.
4. Record the catalog schema and named-pipe protocol. Keep the Unity plugin's runtime target separate from the desktop's .NET 10 target.
5. Establish build, test and package scripts that work from macOS ARM64.

Acceptance: core compiles, each agent has a precise ownership boundary, and the release target is win-x64.

## Stage 2A: native desktop experience

Implement Studio, Library, Director, Audio, Broadcast, Sessions, Health and Settings with persistent state and real service calls. Include an empty library and an add/select original archive path; do not seed fictional games as certified. All actions have disabled, loading, cancellation and error states.

- Studio: actual connection status, selected program preview, camera choices, local format, director controls, launch and stop.
- Library: searchable catalog, compatibility/build details, download/preparation progress, export destination, open export and launch.
- Director: style, shot lock/auto, smoothing and minimum shot duration; settings sent to the running plugin.
- Audio: actual devices, independent volume/mute, meters when available, clear disconnect handling.
- Broadcast: YouTube RTMPS URL/key initially plus local recording; protected local credentials; validate configuration before start. OAuth automation may be included only with an actual configured client ID and working flow; no pretend connected channel.
- Sessions: local history and recordings, real start/stop times, last error and diagnostics.
- Health: actual module availability and measured statistics; unmeasured latency explicitly shown as unverified.
- Settings: export/media paths, accessibility, catalog URL, creator sign-in and Add game only, logs and app information.
- Dialogs: preflight, preparation results, end-stream confirmation, network/device errors, creator login/add game and clear validation messages.

Acceptance: all visible controls either perform their stated action or clearly explain why the required dependency is unavailable. Keyboard access and responsive resizing work. No dark mode.

## Stage 2B: embedded media pipeline

1. Pin an official Windows libobs distribution and verify its download/checksum where supplied.
2. Load native libraries from the packaged runtime with correct dependent-DLL paths and module/data paths.
3. Initialize video/audio once, enumerate registered encoders and source types, expose availability diagnostics.
4. Implement source/scene creation, capture target selection, audio sources, gains and meters.
5. Embed a native preview using libobs display APIs; preserve aspect ratio and avoid CPU-frame copies.
6. Configure 720p30 SDR output and supported hardware H.264. Do not silently report software encoding as NVENC or claim a missing encoder is available.
7. Provide RTMPS and local recording outputs, output signals/errors, cancellation/stop and safe disposal.
8. Keep stream keys out of logs and process arguments.

Acceptance: interop matches the pinned native headers; callback lifetimes and ownership are reviewed; missing Windows runtime/hardware produces actionable diagnostics. Windows hardware execution remains an explicit user acceptance test if no Windows executor is available.

## Stage 2C: supported-game preparation and director

1. Define manifest schema with ID, version, original archive URL/hash, executable relative path, supported build fingerprints, loader/profile/plugin package URLs/hashes and compatibility status.
2. Require genuine game metadata. Offer local archive import for already-downloaded packages.
3. Download to staging with progress and cancellation, verify hashes, enforce size limits and handle partial transfers.
4. Extract archives with path traversal, symlink and overwrite protection. Reject absolute paths and paths outside staging.
5. Apply only declared integration files; never execute arbitrary catalog scripts.
6. Export atomically into a new directory, preserving the original source and writing provenance/launch information.
7. Launch with a fresh session token and discover authenticated director readiness. Failed readiness stays failed.
8. Build a real Unity runtime plugin using engine reference assemblies; reusable rig discovery is best-effort and never proof of certification.
9. Use one program camera at a monotonic 30 Hz schedule; no 20 FPS compliant fallback, no buffered crossfade, no four simultaneous full-size renders.
10. Use safe camera placement, scene reload recovery and human override; log real frame/camera information and clearly separate it from end-to-end latency measurement.

Acceptance: adversarial archives cannot escape staging; cancellation leaves no partial final export; incompatible builds are blocked; plugin compiles against real Unity APIs; no Unity Editor dependency for runtime preparation.

## Stage 3: shared catalog and creator access

Implement a versioned read-only catalog endpoint, creator login/logout/session expiration, and creator-only Add game endpoint. Server validates every field, URL, size, hash and path, rejects duplicate identifiers, and stores records in D1. Deploy secrets with Wrangler; include migrations, development setup and environment example without actual secrets.

Use modern password verification appropriate to platform CPU limits, constant-time comparisons where relevant, bounded requests, login rate limits and short-lived signed sessions. Never weaken password hashing to fit a free-tier marketing promise. An external identity service or paid worker may be required if authentication cost exceeds the selected plan.

Desktop caches a previously verified catalog and displays its freshness. An unavailable backend does not stop an existing prepared game's local preview/recording. Online creator changes cannot succeed offline.

Acceptance: unauthorized users cannot add games, expired/tampered sessions fail, catalog persistence and input validation pass meaningful tests. Deployable package is delivered even if the user connects the Cloudflare account later.

## Stage 4: assembly and orchestration

Create the application composition root and persistent preferences/session store. Connect UI actions to game and media services. Session states: Idle → Preparing → Exported → Launching → DirectorReady → PreviewReady → Live/Recording → Stopping; Failed and Recovering retain actionable reasons. Internet work never blocks the director render loop.

Store secrets using Windows-protected facilities and nonsecret preferences in app data. Keep logs structured and scrub stream keys/auth tokens. Ship a diagnostics export with environment, component versions and recent errors.

Acceptance: coherent end-to-end local workflow, no fake-ready transitions, explicit Windows-only behavior when previewing UI on macOS.

## Stage 5: independent judge review

Each component is scored 1–10 against:

| Category | Weight |
|---|---:|
| Functional correctness and completeness | 30% |
| Reliability, cancellation and resource lifetime | 20% |
| Performance architecture and truthful instrumentation | 20% |
| Security and data integrity | 15% |
| User experience and maintainability | 15% |

The orchestrator reviews code independently, runs relevant tests, and records evidence and defects in `REVIEW_SCORECARD.md`. Scores **must exceed 8/10** before approval. Blocking defects override an average. Rejected work returns to the responsible GPT-6 Sol high agent with concrete corrections, then receives a fresh review. Scores are engineering-review scores, not proof of unrun Windows hardware performance.

## Stage 6: release packaging and delivery

1. Build and test core, service, preparation and backend logic on the Mac.
2. Run a real macOS UI smoke test where possible, with Windows features explicitly unavailable.
3. Cross-publish the release configuration for Windows x64 with its .NET runtime.
4. Package embedded libobs dependencies, plugin files, catalog schema/example, licenses and concise quick-start instructions.
5. Verify PE architectures, required paths, no development secrets, release checksums and archive contents.
6. Deliver `VR-AI-Detector-win-x64.zip` containing `VRAIDetector.exe` and required files. A runnable application folder is acceptable; an installer is optional and must not delay a verified executable package.
7. Include a Windows acceptance checklist: launch, native preview, genuine game integration, audio, recording, YouTube ingest, reconnect, and measured 720p30/≤500 ms local delay.

## External acceptance boundaries

The user intends to test on Windows after receiving the executable. Native Windows capture, GPU encoders, headset performance and end-to-end game latency cannot be certified on this Mac. No Windows test results will be invented. Credentials, real game download rights/URLs and build fingerprints cannot be fabricated. Unsupported catalog entries stay explicitly unsupported until an actual integration passes validation.

## Progress

- [x] Requirements reconciled and detailed plan written.
- [ ] Shared contracts and toolchain ready.
- [ ] Desktop UI implemented and reviewed >8.
- [ ] Embedded media implementation reviewed >8.
- [ ] Game preparation/director implementation reviewed >8.
- [ ] Catalog backend and app integration reviewed >8.
- [ ] Windows publish and package verification complete.
- [ ] Delivery with honest hardware acceptance boundaries.


## Delivery update

Cloudflare is connected and the Worker/D1 catalog is live at `https://download.vr-ai-director.workers.dev`. Creator login uses a generated secret password retained only in the private local credential file. Backend integration and live smoke checks passed. The user chose to supply the first Windows Karting build, so Unity Editor was not reinstalled and no game compatibility was fabricated.

The native app is cross-published for Windows x64 with an embedded libobs runtime. The installer carries Microsoft's signed Visual C++ prerequisite unchanged and runs it only when needed, after verifying its hash/signature, then confirms the installed version. A portable ZIP, full app source ZIP, matching media dependency source ZIP and checksums accompany the setup executable. The UI is being checked against the approved 39-state reference, with product data kept truthful and prototype-only exploration pages excluded. Final component scores and actual verification evidence are in REVIEW_SCORECARD.md.

## 0.1.1 GPU compatibility update

User requested integrated AMD and Intel support before the final rebuild. Work is split across media initialization/selection, pinned runtime packaging/dependency audits, and UI diagnostics. Root reviews vendor-specific H.264 settings and resource ownership, runs all desktop regression tests, then produces a distinct 0.1.1 setup and source package. The approved UI layout and existing Cloudflare deployment remain in use. Actual Windows GPU testing is still a separate acceptance step.

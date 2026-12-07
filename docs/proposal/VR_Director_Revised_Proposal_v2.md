# VR Auto-Director & YouTube Streaming
## Revised proposal v2 | 16 November 2026

**Confirmed scope:** YouTube is the only viewer destination. The local director feed must be at least native 1280 x 720 at 30 FPS, with no more than 500 ms of game-event-to-local-display delay. YouTube viewer delay is allowed. This document supersedes the earlier interpretation that remote viewers needed sub-second delivery.

**Status:** Architecture and implementation specification. The application has not been upgraded or benchmarked as part of this revision. Performance figures below are requirements or proposed budgets, not measured results.

### The improved idea

A creator selects a supported VR game and a directing style, checks a live preview, and starts a YouTube broadcast. An event-aware director chooses clear, comfortable shots automatically. The creator can lock a shot or return to automatic direction without leaving VR. A readiness check explains whether the PC can sustain the required output before going live.

The differentiator is reliable automatic production: meaningful event coverage, stable framing, simple setup, and measured performance. Start with a certified catalog of two games and expand through adapters. Existing spectator-camera products make camera modes alone an insufficient differentiator. [S1]

| Area | What would justify a 9/10 assessment |
| --- | --- |
| Idea | Creators complete the workflow easily; viewers prefer the automatic program over raw headset and fixed-camera footage. |
| Implementation | Two certified game builds, dependable scene recovery, native 720p30, and real Windows/headset measurements. |
| Backend | A small local coordinator owns state, retries, installation, credentials, and recovery with clear component contracts. |
| Pipeline | Bounded local delay, synchronized audio, GPU encoding, observable frame delivery, and network failures isolated from VR. |

These are evidence gates for a 9/10 target, not a claim that writing the design earns four 9/10 scores.

### Non-negotiable output contract

| Requirement | Definition |
| --- | --- |
| Resolution | Native 1280 x 720 program render and encoder input; no 480p image enlarged to 720p. |
| Frame rate | 30 distinct program frames per second in supported operation. Measure production and capture cadence, not just the encoder setting. |
| Local delay | Maximum 500 ms from an event applied in the Unity simulation to its corresponding visible result in the local program preview. |
| Internal targets | Aim for local p95 <= 150 ms and p99 <= 250 ms, leaving headroom below the maximum. |
| Headset | Preserve the game's tracked camera and certify the configured refresh rate on the actual headset and PC. |
| YouTube | Platform playback delay is permitted and measured separately; it is not included in the local 500 ms limit. |

The initial supported platform is Windows 11 x64, a tested Direct3D 11 Unity build, and a verified NVENC-capable NVIDIA GPU. The exact minimum GPU, game settings, and headset refresh rate are established by testing; no GPU model is certified by this document.

<!-- pagebreak -->

# Architecture and end-to-end flow

```text
WinUI creator app / local SessionCoordinator
  |-- catalog + compatibility + install/launch supervision
  |-- authenticated local control --> Unity director plugin
  |-- authenticated local control --> OBS media process
  '-- OAuth + broadcast lifecycle --> YouTube APIs

Unity game
  |-- original XR camera ------------------------> VR headset
  '-- adapter --> shot selector --> 720p30 ProgramTexture
                                     |
                              local program window
                                     |
                           OBS window/game capture
                                     |
                          GPU compositor + NVENC H.264
                                     |
game audio + headset mic --> mixer --> AAC --> RTMPS --> YouTube

Local program preview branches before the network output.
```

### Choose one media implementation

Use a separately supervised OBS Studio process for the first release, controlled through obs-websocket. Create a dedicated profile and scene collection containing only the program capture, game audio, and selected microphone. OBS already provides remote control and mature capture, mixing, encoding, and RTMP output components. [S2]

After the measured prototype passes, a packaged libobs worker may replace the OBS application if reducing setup friction justifies the engineering work. It is a later packaging milestone, not a prerequisite for proving the idea. FFmpeg remains useful for offline inspection; it is not a second competing live pipeline.

### Process boundaries

| Process | Owns | Must never wait for |
| --- | --- | --- |
| Unity game + plugin | Scene state, camera poses, shot scoring, program rendering | OAuth, network retries, encoder completion, or disk logging |
| Creator app | UI, session coordinator, installation, persistent state, health | Synchronous work on the UI thread |
| OBS media process | Capture, mix, encode, RTMPS, reconnect | Unity game-loop execution |

A separate process contains crashes but does not eliminate shared GPU contention. The complete game-plus-stream workload must still pass the hardware qualification test. [S3]

### Creator workflow

1. Select a certified game build and a style: Action, Exploration, or Conversation.
2. Run compatibility, encoder, microphone, capture, and upload checks.
3. Launch the game and wait for the plugin's ready handshake.
4. Show the actual local program preview and audio meters.
5. Create or reconcile the YouTube broadcast and stream, bind them, and verify ingest.
6. Go live, expose shot-lock and stop controls, and monitor health.

YouTube account linking can happen during onboarding, but broadcast creation happens after local readiness. This avoids creating abandoned broadcasts when installation or rendering fails.

<!-- pagebreak -->

# Unity implementation and compatibility

### Replace universal guessing with certified adapters

Keep a reusable director core and define an IGameAdapter contract for head/hands, subjects, semantic events, scene readiness, supported shot types, and fallback view. Rig discovery may suggest an adapter; it must not silently assume that every MainCamera tag represents the player.

Each catalog entry records the game/build hash, Unity version, Mono or IL2CPP backend, architecture, render pipeline, graphics API, XR runtime, loader version, adapter version, and tested settings. Unknown builds are marked unsupported until tested.

For owned open-source builds, integrate the existing Unity package during the build process. Creators still perform zero manual editing. If supporting unmodified binaries is an explicit research requirement, add version-pinned BepInEx packages as a separate compatibility track. Mono and IL2CPP need matching loader/plugin builds; IL2CPP initialization may generate interop files before the ready handshake. [S4]

### One program render, four candidate poses

Maintain OTS, Chase, Wide/Drone, and Smooth POV poses as lightweight candidates. Score their geometry without rendering four full-resolution images. Render one selected program camera to a 1280 x 720 texture at 30 Hz. A development multiview panel may render small previews on demand, but it is disabled in the certified streaming preset.

Preserve the headset camera, tracking, and audio listener. Configure the spectator camera for mono rendering, pipeline-specific XR exclusion, correct culling layers, and its explicit target texture. A camera-depth setting alone is not the compatibility contract. URP exposes its own XR camera setting. [S5]

The adapter declares whether a visible avatar exists. Disable OTS/chase styles that expose missing body geometry. Check UI, first-person-only meshes, skyboxes, post-processing, and hidden camera-dependent objects in every certified scene.

### Scheduling and scene safety

Use a monotonic 30 Hz deadline accumulator. Advance the next deadline by the fixed interval rather than resetting it to now + interval, which can accumulate timing loss when host frames do not align. If late, render the newest state once and record the missed deadline; do not render a burst of obsolete frames.

On scene load, suspend selection, clear stale references, rediscover through the adapter, and signal readiness only after a valid frame. Use a live safe POV when available. A loading slate is an explicit unavailable interval and does not count as a successful 720p30 gameplay sample.

### Protect the quality floor

Degrade in this order: disable previews; reduce spectator shadows and post-processing; simplify spectator culling and camera behavior; switch to a cheaper certified view. Keep program resolution and cadence at 720p30. If the PC still cannot sustain them, report the profile as unsupported or the stream as degraded. Never call a 20 FPS or upscaled 480p fallback compliant.

<!-- pagebreak -->

# A director that produces watchable footage

### Event-aware, confidence-aware shot selection

Keep deterministic rules as the first shipping baseline. Evaluate candidate quality at 20 Hz and update poses every Unity frame. Use adapter events such as overtakes, object interactions, damage, dialogue, and checkpoints. Motion and audio activity are supplementary signals; they should not be the only definition of importance.

First reject unsafe shots: camera inside geometry, invalid subject, wrong scene, unsupported avatar view, or severe occlusion. Rank remaining shots with normalized framing, visibility, event relevance, stability, and continuity terms. Style presets change weights and shot durations. Log the winning score, confidence, and reason code.

| Control | Initial setting to tune through viewer tests |
| --- | --- |
| Normal shot duration | At least 2 seconds; continuous video continues throughout. |
| Switch margin | New shot must improve normalized quality by about 0.15. |
| Persistence | Improvement must persist across two decision ticks. |
| Emergency override | Invalid or heavily occluded current shot bypasses the duration rule. |
| Critical-event response | Aim to choose a suitable shot within 150 ms of the adapter event. |
| Transitions | Hard cuts by default; avoid blending a frozen old frame for 350 ms. |
| Motion | Horizon lock, bounded angular speed, and damping tuned without long trailing lag. |

Shot duration is not video buffering. A two-second hold retains a viewpoint while new live frames continue at 30 FPS.

Use visibility samples across the important subject and a camera-volume collision check. A clear ray to one center point is insufficient for body visibility or near-plane clearance. Exclude subject colliders from wall checks where appropriate. Apply a stable fallback whenever all candidate scores are poor.

### Human control and learning

Provide in-headset shot lock, return-to-auto, and safe-POV controls. Human override is immediate and remains authoritative until released. Record overrides with the feature snapshot and timestamp to build useful training data.

Keep the existing learned-director interface, but promote a model only after it beats the rule baseline on held-out sessions and viewer preference. Split by session and game, not randomly by neighboring frames. Compare against majority-camera, fixed-follow, and raw-headset baselines. Report per-event coverage and shot quality, not only label accuracy.

The October workspace report records a first model at 0.41 agreement, equal to the majority-camera baseline. It establishes that a training path existed, not that the model improved directing. The revised project should collect labels from real human directors across varied scenes.

### Product-quality evidence

Use a counterbalanced comparison with 12-20 viewers as a pilot: raw headset, fixed spectator camera, rule director, and candidate learned director. Score action clarity, comfort, event coverage, and preference. A proposed promotion gate is at least 70% preference over the fixed-camera baseline, with uncertainty reported; a small pilot is not conclusive market validation.

<!-- pagebreak -->

# Capture, audio, encoding, and YouTube

### Certified baseline settings

| Setting | Proposed starting configuration |
| --- | --- |
| Program | 1280 x 720, 30 FPS, 16:9, SDR Rec.709 |
| Capture | Game/program window only, using a tested OBS window or game capture method |
| Video codec | Hardware H.264 via NVENC; verify actual hardware encoder activation |
| Rate control | CBR, initially 4 Mb/s; qualify 3-5 Mb/s against fast-motion quality |
| Encoder delay | Low-latency preset, look-ahead disabled, B-frames disabled initially |
| Keyframes | 2-second interval: 60 frames at 30 FPS |
| Audio | Game plus microphone, 48 kHz stereo mix, AAC at 160 kb/s |
| Delivery | RTMPS to the API-provided YouTube endpoint |
| Playback setting | YouTube low latency initially; ultra-low latency if desired and stable |

These are engineering starting points, not guaranteed optimum settings. YouTube documents its encoder and keyframe expectations; NVIDIA documents the tradeoff between look-ahead, buffering, and latency. [S6, S7]

Use a fixed native-size program output independent of the operator resizing the main UI. Test the selected capture method for window focus, minimization, device changes, and DPI scaling. If the selected path stops producing fresh frames, mark it unhealthy rather than encoding a frozen image indefinitely.

A native shared-D3D11-texture capture source is an optimization milestone if profiling shows window capture is the bottleneck. Cache Unity texture handles at initialization, manage resource lifetime and GPU synchronization, and avoid CPU readback. Do not claim zero-copy simply because the texture has a native pointer. [S8]

### Separate audio paths and synchronize them

Capture game audio using an application audio source where supported and the headset microphone as a separate input. Windows Graphics Capture captures image frames; audio needs its own capture and mix path. Avoid capturing the microphone again through desktop monitoring. Add independent gain, mute, limiter, meters, and device-disconnect handling. [S9]

Use the media engine's common monotonic clock, timestamp both sources, resample audio when clocks drift, and measure an audio/video sync error target of <= 40 ms. Do not move the player's audio listener to the spectator camera. For the first release, the stream uses the player's game mix.

### Keep local delay bounded during network failure

Give capture and encode queues bounded capacity; measure the pinned OBS build rather than assuming its defaults meet a budget. Do not allow a reconnect to create a backlog of old program frames. On output failure, restart the affected RTMPS session from current media when necessary. Dropping encoded reference frames arbitrarily can corrupt video, so use the media engine's supported recovery/keyframe mechanisms.

The local preview must continue without internet. YouTube viewer delay is separately reported and accepted; its low-latency modes are described in seconds. [S10, S11]

<!-- pagebreak -->

# Local backend and operational behavior

### Keep the backend small and explicit

Use C#/.NET with WinUI 3 for the creator app and a testable SessionCoordinator library. Store compatibility manifests, local settings, and resumable session IDs in local files or SQLite. Keep tokens in Windows-protected credential storage. No custom cloud media service, SFU, Redis cluster, or separate viewer application is needed for the confirmed scope.

The coordinator talks to the Unity plugin through an authenticated, current-user-scoped named pipe. Use authenticated obs-websocket for OBS control and restrict access to the local machine. Pin the protocol and OBS release used in certification. Do not send raw video or audio through the control channel.

| Contract | Required information |
| --- | --- |
| PluginHello | Protocol, process ID, session ID, game/build, adapter, backend, render pipeline |
| DirectorReady | Active scene, rig validity, supported shots, texture/window identity, actual dimensions |
| Health | Frame IDs, missed deadlines, render/capture/encode rates, queue age, CPU/GPU timings, audio health |
| Commands | SetStyle, LockShot, AutoMode, SafePOV, Stop; request ID and acknowledgement |
| Heartbeat | Every second with monotonic timestamp; recover or fail after a bounded timeout |

### Session state machine

Idle -> Preflight -> Preparing -> Launching -> DirectorReady -> PreviewReady -> BroadcastPrepared -> Publishing -> Live -> Stopping -> Idle.

Use explicit Failed, Recovering, and Degraded transitions with error codes and actionable UI. Each transition has a timeout. Persist the session and YouTube resource IDs before retrying. An ambiguous API timeout must trigger reconciliation, not blind duplicate creation.

Google account linking uses the desktop OAuth flow with system-browser login, PKCE, a loopback redirect, and protected refresh-token storage. Request only the scopes needed for the chosen operations. [S12]

Create or reuse a suitable liveStream, create the liveBroadcast, bind them, start publishing, confirm stream activity, then transition live or use the documented auto-start behavior. Stop cleanly and record completion. Handle live-streaming eligibility, token expiry, API failures, and ingest errors as normal application states. [S13]

### Failure policy

| Failure | Required response |
| --- | --- |
| Adapter invalid after scene change | Safe live POV or explicit loading state; reacquire scene objects |
| Encoder crash | Game keeps running; restart media process and verify fresh capture |
| Network disconnect | Local feed stays live; reconnect with bounded backoff and current frames |
| GPU overload | Reduce spectator effects first; report failure if 720p30 cannot be sustained |
| Microphone unplugged | Show clear warning, preserve game audio, allow device reselection |
| Install/loader failure | Restore only files changed by this app; retain diagnostic log |

Installation is reversible and version-aware. Do not overwrite an existing mod loader without detecting conflicts. Log structured events and timings while redacting tokens and stream keys. Health monitoring reports separate local-ready and YouTube-live states.

<!-- pagebreak -->

# Latency budget and acceptance tests

### Local budget: target 150 ms, hard acceptance limit 500 ms

| Stage | Proposed allocation |
| --- | --- |
| Wait for next 30 Hz program frame | 34 ms |
| Spectator rendering and GPU handoff | 16 ms |
| Capture scheduling and OBS composition | 50 ms |
| Local display presentation | 34 ms |
| Scheduling margin | 16 ms |
| Total local-preview design budget | 150 ms |

These allocations are not measurements. Validate the sum on the certified PC. Track event-to-encoded-packet time separately, with an initial <= 200 ms target; upload and YouTube playback are outside the local preview contract. A two-second keyframe interval does not imply waiting two seconds to encode each frame.

Define t0 as the simulation event timestamp and t1 as its visible presentation in the local program preview. Check both the Unity program window and OBS's composited preview; the slower path must meet the limit. Use a test scene with a high-contrast event counter. Correlate Unity frame IDs, capture timestamps, and encoder timestamps on a common monotonic clock. Verify physical display timing with a high-frame-rate camera and a reference event indicator, accounting for reference/display delay. Timestamp logs alone do not prove display latency.

Measure director reaction separately. An event may be displayed live before the director selects a better angle; report both transport/display delay and event-to-shot-response time.

### Release gates

| Gate | Required evidence |
| --- | --- |
| Real 720p30 | Native render and captured frames are 1280 x 720; distinct frame IDs confirm 30 FPS. Declare the counting interval and timing uncertainty. Duplicates do not count as new frames. |
| Local delay | Report p50/p95/p99 and maximum. Any measured value above 500 ms in the declared supported gameplay scenario fails; report the full trace. |
| Stability | Three 30-minute runs per certified game/hardware profile, including motion-heavy scenes and normal transitions. |
| Audio | Flash/click sync test at start and end; <= 40 ms sync error target, with no accumulating drift. |
| VR impact | Baseline and streaming CPU/GPU frame times plus compositor missed/reprojected frames at the chosen refresh rate. |
| Recovery | Exercise network loss, expired credentials, encoder termination, microphone loss, scene reload, and stop/restart. |
| Director quality | Held-out sessions and viewer comparisons beat fixed-camera and rule baselines before learned-mode promotion. |

At 90 Hz the headset has about 11.1 ms per frame; qualification must examine tail frame times, not only average FPS. Set the final overhead allowance from measured headroom. Protecting the headset can require declaring a PC/profile unsupported rather than lowering the stream below its floor.

Startup, reconnect, loading screens, and unavailable intervals are reported explicitly. They must not be hidden by excluding them from a success report. A finite test establishes observed compliance, not an absolute promise across arbitrary future hardware failures.

<!-- pagebreak -->

# Migration plan and team ownership

### Reuse the current capstone foundation

The existing source contains game adapters, rule and learned directors, switching controls, telemetry, and program output. The dated October status reports describe successful desktop Unity tests, but no verified Windows/headset performance. Their web-stream result was approximately 854 x 480 at 14 FPS with unmeasured latency. That historical result does not satisfy the new requirement.

| Existing component | Planned change |
| --- | --- |
| CameraRig.cs | Certified 1280 x 720 preset; fixed-deadline 30 Hz schedule; one program render; disable production previews |
| PerformanceGovernor.cs | Replace its 20 Hz final fallback with cheaper spectator rendering and explicit unmet-requirement state |
| WebStreamer.cs / MJPEG | Retain only as optional legacy debug tooling; remove from the production YouTube path |
| ProgramOutput.cs | Stable capture target, native program size, fresh-frame diagnostics; hard cuts initially |
| GameModel / adapters | Formalize build compatibility, scene lifecycle, avatar capabilities, and safe-view contract |
| RuleBasedDirector / SwitchController | Event-aware quality, multi-point occlusion, confidence, and reason logging |
| TelemetryLogger | Frame timestamps, deadline misses, camera-change reasons, and structured health |
| New desktop coordinator | Profile provisioning, OAuth, launch, local IPC, YouTube lifecycle, and recovery |

The current scheduler sets its next render to now + interval, the governor can reduce program output to 20 Hz, and WebStreamer defaults to 854 x 480 at 15 FPS. These are concrete migration items. This proposal does not silently change those files.

### Build in gates, not four disconnected projects

| Order | Owner | Deliverable and exit gate |
| --- | --- | --- |
| 1 | Runtime + media | One game, fixed camera, local 720p30 capture and latency measurement on Windows/headset |
| 2 | Media + app | OBS profile, audio mix, NVENC and a private/unlisted YouTube test with correct lifecycle |
| 3 | Director + runtime | Automatic shots with meaningful events; no regression of gate 1 |
| 4 | App + runtime | One-click preparation, adapter handshake, scene recovery and controlled failure handling |
| 5 | All tracks | Second certified game, repeated performance tests, viewer pilot, reproducible report |
| Later | Compatibility track | Unmodified-binary injection, additional Unity pipelines, other GPU encoders, embedded libobs packaging |

The first deliverable should be a measured single-game vertical slice. Build the launcher polish and broader injection support after that succeeds. This keeps the largest uncertainties visible early.

### Evidence required before the final 9/10 claim

Ship the certified build manifest, exact PC/headset/driver settings, reproducible runbook, latency traces, actual-frame-rate logs, recovery results, and viewer-study report. Rate the implementation from that evidence. A clearer proposal can improve design quality immediately; it cannot substitute for hardware validation.

<!-- pagebreak -->

# References and evidence boundaries

Official sources checked on 16 November 2026. Proposed budgets, settings, scope, architecture, and acceptance gates are engineering recommendations; the sources establish relevant platform behavior, not this project's performance.

- **S1:** [LIV Creator Kit](https://liv.tv/blog/liv-creator-kit-is-now-live) — existing first/third-person capture and stabilization features.
- **S2:** [OBS WebSocket](https://github.com/obsproject/obs-websocket) — OBS application control interface.
- **S3:** [OBS encoding performance troubleshooting](https://obsproject.com/kb/encoding-performance-troubleshooting) — GPU contention and rendering overhead.
- **S4:** [BepInEx IL2CPP installation](https://docs.bepinex.dev/master/articles/user_guide/installation/unity_il2cpp.html) — architecture-specific loader packages and first-run preparation.
- **S5:** [Unity URP additional camera data](https://docs.unity3d.com/Packages/com.unity.render-pipelines.universal@14.0/api/UnityEngine.Rendering.Universal.UniversalAdditionalCameraData.html) — pipeline-specific XR camera configuration.
- **S6:** [YouTube encoder settings](https://support.google.com/youtube/answer/2853702?hl=en) — live encoder and keyframe guidance.
- **S7:** [NVIDIA encoder guide](https://docs.nvidia.com/video-technologies/video-codec-sdk/13.1/nvenc-video-encoder-api-prog-guide/index.html) — encoding and buffering tradeoffs.
- **S8:** [Unity native texture pointer](https://docs.unity3d.com/ja/2020.3/ScriptReference/Texture.GetNativeTexturePtr.html) — native graphics-resource access and synchronization caveat.
- **S9:** [Windows screen capture](https://learn.microsoft.com/en-us/windows/apps/develop/media-authoring-processing/screen-capture) and [application audio loopback](https://learn.microsoft.com/ja-jp/samples/microsoft/windows-classic-samples/applicationloopbackaudio-sample/) — distinct video and audio acquisition paths.
- **S10:** [YouTube latency modes](https://support.google.com/youtube/answer/7444635?hl=en) — viewer latency and buffering tradeoff.
- **S11:** [YouTube RTMPS ingestion](https://developers.google.com/youtube/data/live/guides/rtmps-ingestion) — encrypted ingest endpoint and protocol.
- **S12:** [Google desktop OAuth](https://developers.google.com/identity/protocols/oauth2/native-app) — native application login, PKCE, and redirect flow.
- **S13:** [Life of a YouTube broadcast](https://developers.google.com/youtube/data/live/life-of-a-broadcast) — resource binding, ingest readiness, and lifecycle.

### Local material reviewed

- Original: Automated VR Streaming & AI Director Workflow.pdf, two pages, supplied by the user.
- docs/10_status_2026-10-13.md and docs/11_web_stream_2026-10-14.md: historical observations, not newly reproduced benchmarks.
- AutoDirector package README and training README: existing structure and training approach; dated status reports supersede stale README claims where they conflict.
- Runtime/Cameras/CameraRig.cs, Runtime/Output/PerformanceGovernor.cs, and Runtime/Streaming/WebStreamer.cs: source inspection supporting the migration list.

The deliverable is a revised proposal and implementation specification. No Windows hardware run, live broadcast, source-code upgrade, or new model evaluation is claimed.

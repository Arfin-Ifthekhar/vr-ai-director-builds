# Windows acceptance — VR AI Director 0.1.1

Status: **pending actual Windows execution**. Cross-publishing and unit tests cannot establish GPU compatibility, VR performance, or 500 ms local latency. Use this checklist with the user's supplied Karting Windows build before treating a catalog entry as Supported for distribution.

## Test environment
Record Windows version, CPU, RAM, GPU model and driver, monitor resolution/scaling, headset/runtime, game exact SHA-256, and app release SHA-256. This release targets Windows 11 x64 with NVIDIA NVENC, AMD AMF or Intel Quick Sync H.264. Keep at least enough free disk for original download + expanded export + recordings. The preparation extractor caps aggregate expanded content at 8 GiB.

## Install and launch
- Run the setup executable on a standard Windows installation. Confirm the Microsoft prerequisite is downloaded directly from Microsoft if needed, Authenticode/checksum verification passes, and setup stops clearly on failure. Test reboot-required handling.
- Start the app as the normal user from Start. It must start without .NET or OBS installed separately.
- Check Health: libobs modules loaded, a hardware H.264 encoder initialized, camera/audio devices enumerate. Distinguish registered encoder capability from successful encoder startup.
- Test 100%, 125%, 150% and 200% display scaling; preview fills its intended region and dialogs fit. Navigate across pages while the game remains running; preview must return without flicker or source reset.

## Karting integration
- Verify the supplied archive hash, executable hash, Windows x64 Unity Mono runtime, Unity version and renderer. Do not label a profile Supported using source inspection alone.
- Create an explicit game-specific integration/profile package and verify its SHA-256. Install loader and plugin into an exported copy; retain original archive unchanged.
- Run preparation success, cancellation, checksum mismatch and interrupted download. No partial final folder should appear after failure.
- Launch the export through the app. Confirm authenticated telemetry, correct kart/head resolution and actual completed program frames.
- Verify URP/built-in renderer as applicable, scene loading, finish/restart, pause menus and head-tracking preservation. No camera takes control of the player's headset.
- Exercise four candidate shots, automatic selection, lock, safe view, smoothing and minimum shot duration. Camera must not enter geometry or show stale previous-scene frames.
- Simulate pipe disconnect/reconnect. No session token should appear in UI, logs or command lines.

## GPU compatibility matrix

Run the capture/output and sustained-load checks independently on an NVIDIA NVENC PC, an AMD AMF PC, and an Intel Quick Sync PC. Include an Intel integrated GPU and an Intel Arc discrete GPU where available, plus a hybrid laptop. Record exact model, driver, OS build, selected encoder ID/name and failures; this is a test matrix, not a claim that every GPU is compatible.

- Verify the selected encoder is actually initialized, and its name agrees across System health, Broadcast and preflight.
- Test hardware initialization failure on the preferred candidate and successful fallback to another supported hardware candidate. Invalid stream keys or network errors must not trigger encoder hopping.
- Test a machine with no usable hardware H.264 encoder: library/settings must remain usable, output must be unavailable with a clear message, and no CPU fallback or reduced resolution may silently activate.
- Start recording then streaming, and reverse the order. Both outputs must share the selected encoder; stopping one must leave the other active. Repeat after a failed start and after both have stopped.
- Check native hardware probing during startup does not block normal UI responsiveness or leave orphaned helper processes.
- Windows 10 x64 should be recorded as a separate compatibility result, including its edition/build; it is not certified by the Windows 11 results.

## Capture and output
- Confirm the embedded capture sees the **director program view**, not the headset mirror. Game window size changes must letterbox into the 1280×720 output without cropping.
- Record 10 minutes to MKV with game audio and microphone. Play the file and verify decodable H.264, 1280×720, constant output 30 FPS and 48 kHz audio. Confirm underlying game program frames also sustain 30 FPS; duplicate output frames are not evidence of native 30 FPS.
- Verify game-only audio isolation, mono/stereo microphones, mute/gain, correct nonzero meters, hot unplug and device changes. Avoid desktop audio leaking from unrelated apps.
- Use a private/unlisted YouTube stream for ingest testing. Confirm server-reported live video/audio; a local start button alone is insufficient. Verify recording and stream can run together using the shared encoder.
- Stop recording/stream and close the app. Confirm finalized recording, stopped helpers, released capture and no crash. During active recording, close must await stop/flush or keep the window open with an error.
- Interrupt internet while streaming. Confirm the app reports the real output failure, preserves a playable recording and permits recovery. Test wrong stream key without logging/revealing it.

## Local latency and sustained load
Target: **game event → local director preview ≤500 ms, native 720p30 minimum**. YouTube viewer delay is outside this target.

Use a visible frame counter or timestamp marker rendered in the actual game event path and visible in the program view. Film the game event and the local preview in the same high-frame-rate camera shot, or implement calibrated frame-ID readback with a shared monotonic clock. Measure at least 1,000 events across scene changes, shot transitions and stream+record load. Record median, p95, p99 and maximum; the user's requirement is the **maximum**, not only the average. Capture/encode FPS alone is not latency. A software-only estimate without presentation timing is not proof.

Run at least 30 minutes with the headset active. Record program completed-frame rate, output FPS, game/headset frame times, dropped/lagged frames, GPU encoding utilization, CPU and memory. Reject acceptance if the program falls below 30 FPS or any measured local event exceeds 500 ms. Do not silently drop below 720p30 to meet load. Report the unsupported hardware/workload rather than claiming success.

## Creator and catalog
- Fresh install loads the deployed HTTPS catalog automatically. Empty catalog state is honest until a genuine integration is added.
- Anonymous users cannot add games. Wrong password and expired/revoked sessions fail. Creator UI exposes Add game only.
- Add a validated game, restart a separate app instance and refresh: entry must appear. Duplicate ID cannot overwrite the first entry.
- Verify the stream key is protected using Windows CurrentUser DPAPI and absent from preferences JSON, reports and release files.

Record results and actual measurements in `WINDOWS_ACCEPTANCE_RESULTS.md`. Do not replace pending results with assumptions.

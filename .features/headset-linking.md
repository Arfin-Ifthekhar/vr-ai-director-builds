# Headset page: Meta Quest Link, SteamVR, Virtual Desktop (2026-11-19)

**Intent.** Connect a headset from inside the app and warn before launching without one.

**Summary.** `HeadsetLinks` reads the active OpenXR runtime (HKLM\SOFTWARE\Khronos\OpenXR\1), finds Meta Quest Link (registry Base or Program Files\Oculus), SteamVR (Steam app 250820) and Virtual Desktop Streamer, checks their processes, and starts or installs them. New Headset page with live status every 4 s, a runtime-mismatch warning, step-by-step guides (Quest cable, Air Link, Virtual Desktop, Steam Link, other headsets), a sidebar status button, a pre-launch check, and live headset status in Studio and Health.

## Layers
- GameIntegration: `HeadsetLinks.cs` (new, `IHeadsetSystem` for tests).
- App: `MainWindow.Headset.cs` (new), Pages list (+headset, CREATE group is now 6), sidebar footer, Studio/Health headset values, `LaunchGameAsync` check, new headset icon in `Ui.cs`.
- Tests: `HeadsetLinksTests` (10), journey and audit UI tests.

## Removal
Delete `HeadsetLinks.cs`, `MainWindow.Headset.cs`, the tests; restore the Pages list, footer, Studio/Health lines and the launch check from the snapshot.

## Addition 2026-11-19 — check the headset itself, not just the app

**Why:** "Ready" used to mean only that the headset app's process was running; Quest Link runs with the headset off.

**How:** `OpenXrProbe` (GameIntegration) reads the active runtime's manifest, loads its library, negotiates the
loader interface, creates an instance (no extensions, no session), calls `xrGetSystem(HEAD_MOUNTED_DISPLAY)` and
destroys the instance. `XR_ERROR_FORM_FACTOR_UNAVAILABLE` (-35) = no headset; success = connected; anything else =
Unknown. It runs in a child copy of the app (`VRAIDirector.exe --headset-probe <manifest>`, 10 s limit, answer on a
`VRAID-HEADSET` line), so a runtime DLL never loads into the app.

**When it asks:** only when the app that is the active OpenXR runtime is already running (asking SteamVR's runtime
would start SteamVR). Answers are reused for 20 s; Check again and the pre-launch check ask fresh; never while a game
session is running (last answer kept). Restarting the headset app forgets the old answer.

**UI:** Headset page pill Ready / Headset not found / App running / Not connected; sidebar, Studio, Health and the
Get started step use the same states; launching with "no headset found" shows the connect-first dialog.

**Files:** new `src/VRAIDetector.GameIntegration/OpenXrProbe.cs`; edited `HeadsetLinks.cs` (HeadsetStatus.Presence,
HeadsetCheck, ProbeHeadset with a default on IHeadsetSystem, cache), GameIntegration csproj (AllowUnsafeBlocks),
`src/VRAIDetector.App/Program.cs` (probe argument), `MainWindow.Headset.cs`, `MainWindow.HealthReference.cs`,
`MainWindow.GettingStarted.cs`. Tests: `HeadsetPresenceTests.cs`, `LinkSimulation/fake_openxr_runtime.c`,
`LinkSimulation/FakeOpenXrRuntime.cs` (also linked into App.Tests), `App.Tests/HeadsetProbeProcessTests.cs`,
updated fakes in HeadsetLinksTests/UiAuditTests and PlayerJourneyUiTests.
Snapshot: `.features/originals-2026-11-19/before-headset-presence.tgz`.

**Verified:** fake runtime built with clang validates every struct (type, version, size); two layout/error-code
mutations made tests fail. The real app binary answers as a child process. Not verified: real Meta, SteamVR or
Virtual Desktop runtimes on Windows (whether SteamVR lists the check briefly as an app is unknown).

**Remove:** restore the snapshot files, delete OpenXrProbe.cs and the new test files, drop AllowUnsafeBlocks and the
App.Tests Compile link. Nothing is stored, so nothing outlives removal.

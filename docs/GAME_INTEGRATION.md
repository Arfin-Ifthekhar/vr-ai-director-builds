# Game preparation and Unity director

## Support boundary

The catalog starts empty. A game is preparable only when its manifest says `Supported`, names a Unity Mono build, supplies an exact SHA-256 for the original archive and executable, names a game-specific `AdapterId`, and includes one or more HTTPS integration ZIP packages with exact SHA-256 values. `generic` cannot be used as a supported adapter. The executable hash is the build fingerprint in the current core schema; one manifest covers one executable build. A changed build needs a new manifest/version. The app validates all hashes against actual downloaded or locally selected bytes. No game URL, hash, profile, or certification has been invented for this release.

The user may select an existing original game ZIP instead of downloading it. Its SHA-256 still has to match the manifest; its download URL may be empty only for this local selection. The original is read and copied into staging; it is never edited. Up to eight integration ZIP packages are downloaded from public HTTPS URLs, pinned by hash, and overlaid into a new export folder. Every redirect must remain public HTTPS. The package `Destination` is a relative directory. A package with `Destination: ""` targets the game root. Packages cannot overwrite original files or earlier packages. Catalog manifests cannot invoke scripts.

`GamePreparationService` rejects traversal, absolute and Windows device paths, duplicate names (case-insensitive), ZIP symlinks/special entries, conflicts, large entry counts, expansion over 8 GiB, and compression ratios over 200. It publishes via a same-volume directory move and cleans staging on failure or cancellation. The export has `vraidetector-export.json` provenance. `GameLaunchService` rechecks the executable fingerprint before launching on Windows.

## Build the runtime plugin

Run `scripts/build-plugin.sh` from the repository. It verifies pinned SHA-256 values before using the official [BepInEx 5.4.23.6 Windows x64 release](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6) and the Unity-authored `UnityEngine.Modules` 2021.3.33 reference package from NuGet. The plugin targets .NET Standard 2.0 and compiles against real UnityEngine and BepInEx DLLs. Build references remain in `plugins/dependencies`; only `plugins/artifacts` is intended for release packaging. The artifacts are:

- `BepInEx_win_x64_5.4.23.6.zip`: official loader package, applied to the game root.
- `vraidetector-director-plugin-1.0.0.zip`: the compiled DLL at `BepInEx/plugins/VRAIDetector.UnityDirector.dll`.
- `SHA256SUMS`: hashes of both packages.

The loader package and plugin ZIP can be uploaded to HTTPS hosting for versioned catalog manifests. Each supported game also needs a tested profile ZIP containing `BepInEx/config/vraidetector-profile.json`. Its hash and HTTPS URL belong in `IntegrationPackages`. The loader, plugin, and profile ZIPs may be separate entries. This preparation runs without Unity Editor.

A minimal profile is:

```json
{
  "AdapterId": "your-tested-game-adapter-id",
  "HeadPath": "/PlayerRig/Head",
  "UseActiveStereoCamera": false,
  "HeadCameraNameContains": "",
  "EventAdapterType": "",
  "SubjectPaths": [],
  "OcclusionMask": -1,
  "FocusHeight": 0.1,
  "CollisionRadius": 0.35
}
```

The profile file is limited to 64 KiB and must be valid UTF-8. For a stable hierarchy, `HeadPath` must resolve through `GameObject.Find` in the supported build. It can also name a dynamically created object such as Karting's `AutoDirector_KartHeadAnchor`; discovery retries until the object exists. For dynamically spawned XR rigs, leave `HeadPath` empty, set `UseActiveStereoCamera` to `true`, and set `HeadCameraNameContains` to a game-specific camera name fragment. The resolver retries until a matching active stereo camera appears and after each scene load; it excludes its own program camera. `EventAdapterType` may name a game-specific `MonoBehaviour` type exposing a public `EventRaised` event with `Type` and `Position` fields, such as `Capstone.AutoDirector.KartingSupport.KartingAdapter`. When configured, `Ready` requires the adapter to bind. `SubjectPaths` is reserved for a future profile revision. A profile still needs validation against the actual game because camera names may be ambiguous or an adapter may be absent from a scene. Do not publish `Supported` until the loader, profile, game-specific event integration if needed, headset behavior, and capture surface have been tested on that exact game build.

## Runtime and protocol

Launch passes `VRAIDETECTOR_PIPE`, `VRAIDETECTOR_TOKEN` (fresh 256-bit random token), and `VRAIDETECTOR_ADAPTER` in the process environment. The plugin hosts a local named pipe and accepts a newline-delimited JSON `hello` containing that token. It replies with `{"type":"hello_ack","accepted":true}` only after a constant-time comparison. Commands use `{"type":"command","kind":"LockShot","value":"Wide"}`; kinds are `SetStyle`, `LockShot`, `Automatic`, `SafeView`, `SetSmoothing`, and `SetMinimumShotSeconds`. Telemetry messages use `{"type":"telemetry","data":{...}}` with the fields in `DirectorTelemetry`. The desktop waits for the actual pipe authentication; merely starting a process does not imply director readiness.

The plugin has one 1280×720 RenderTexture and one program camera enabled on phase-locked 30 Hz deadlines. It uses Unity's regular camera pipeline, including URP, and counts a frame only after Unity's camera-completion callback. It computes four cheap candidate poses without rendering four camera views, then applies deterministic, event-aware scores, smoothing, minimum shot time, and lock/automatic overrides. The smoothing control affects shot scores and camera movement; movement uses a capped time constant of 20% of the setting, up to 0.2 seconds. Sphere casts and line casts avoid geometry and blocked shots. Scene loads force head and event-adapter reacquisition. The player's headset camera and audio listener are left untouched. The chosen program texture is drawn aspect-fit over an opaque black background in the Unity desktop mirror window; when the view is unsafe or stale, the mirror draws only the black background. `Ready` becomes true only after a frame is rendered and presented. `FrameId` counts completed camera renders and `ProgramFps` is measured from those callbacks; if the game cannot sustain 30 Hz, the telemetry exposes the shortfall. Telemetry JSON is refreshed at 8 Hz. No 20 Hz compliant fallback or frozen crossfade is used.

`LocalLatencyMs` stays null because this implementation does not yet measure game-event-to-desktop-preview delay. The desktop client discards any value on the pipe so it cannot be mistaken for that measurement. Windows VR headset performance, mirror-window capture compatibility, actual 720p30 distinct frame delivery, and ≤500 ms local delay require hardware acceptance testing. The plugin's draw target is the game's desktop mirror window; games that do not expose a capturable mirror need a specific tested output adapter.

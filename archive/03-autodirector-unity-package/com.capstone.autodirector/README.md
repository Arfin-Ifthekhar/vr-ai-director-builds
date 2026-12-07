# AutoDirector (v0.3.0, scaffold)

Adds four spectator cameras (Wide, Follow, Orbit, CloseUp) to a Unity VR game and picks the best one for a live stream.
The stream output is one clean "Program" view that OBS captures.

> Status: scaffold. It compiles against a stand-in for the Unity API and its switching logic is tested, but it has **not been run inside Unity or a headset yet**. Expect to tune camera offsets and the NorthStar adapter on first run.

## What is in the package

| Path | Purpose |
|---|---|
| `Runtime/Core/GameModel.cs` | `IGameAdapter`, `Subject`, `GameEvent`, `ShotKind`, `GameAdapterBase` |
| `Runtime/Cameras/ShotCamera.cs` | One camera: smoothed pose per style, wall avoidance, no head roll |
| `Runtime/Cameras/CameraRig.cs` | Creates the 4 cameras, throttles rendering, computes per-camera features |
| `Runtime/Director/RuleBasedDirector.cs` | v1 scoring rules (`IDirectorBrain`); the baseline a learned model must beat |
| `Runtime/Director/SwitchController.cs` | Anti-flicker: score smoothing, min shot length, margin, forced cuts |
| `Runtime/Director/AutoDirectorController.cs` | Ties it together; rule or learned brain, label mode, hotkeys, overlay |
| `Runtime/Director/FeatureEncoder.cs` | Model input encoding (mirrors `training/autodirector_ml/schema.py`) |
| `Runtime/Director/LearnedDirector.cs` | Runs the exported model (plain C#, no extra packages) |
| `Runtime/Output/MultiviewMonitor.cs` | 2x2 view of all four cameras for the human labeller; F9 = clean full-window program view |
| `Runtime/Output/ProgramOutput.cs` | Shows the live camera (with crossfade) on a chosen display for OBS |
| `Runtime/Output/PerformanceGovernor.cs` | Optional: lowers spectator-camera cost in steps when fps drops below the target |
| `Runtime/Demo/` | Headset-free test world + simulated human label bot (namespace `Capstone.AutoDirector.Demo`) |
| `Editor/AutoDirectorMenu.cs` | Tools > AutoDirector menu (add director to scene, open log folder) |
| `Runtime/Telemetry/TelemetryLogger.cs` | JSONL log of state, events, features and the chosen camera |
| `Samples~/NorthStarAdapter` | Adapter for Meta's Unity-NorthStar |
| `Samples~/Karting` | Adapter, autopilot opponents, race spawner and Karting editor menu for VTXraiLab's VR_Karting_Microgame |
| `Tests/Editor` | NUnit tests (12): switching logic, learned model, force-cut |

## Try it without a headset or a game (demo scene)

Open any scene, choose **Tools > AutoDirector > Add Director To Scene (Demo, no headset)**, press Play. (Manual way: empty GameObject > Add Component **DemoBootstrap**.) A walking "player", three NPCs and random events appear in a small arena; you see the 2x2 camera monitor and the director switching. Tick **Simulated Human Labels** to have a bot generate labelled sessions (test data only), or **Use Learned** to run a trained model. **Program Output Display** = 1 also sends the clean program view to Display 2; **Add Performance Governor** adds the fps safety net. In Unity 6 projects using the new Input System, set Project Settings > Player > Active Input Handling to **Both** so the F-keys work.

## Setup (NorthStar)

1. Clone Unity-NorthStar **with Git LFS** (`git lfs install` first), open with Unity 6000.0.59f2 or newer.
2. Add this package: Window > Package Manager > + > Add package from disk > `Packages/com.capstone.autodirector/package.json`.
3. Copy `Samples~/NorthStarAdapter/NorthStarAdapter.cs` into the game's `Assets/` folder.
4. In a gameplay scene (e.g. `#GameplayBeats/Launch` or a Beat scene) choose **Tools > AutoDirector > Add Director To Scene (NorthStar)**. It creates the `AutoDirector` object with `CameraRig`, `TelemetryLogger`, `ProgramOutput`, `NorthStarAdapter`, `MultiviewMonitor`, `AutoDirectorController` already wired. (Manual way: add those components yourself and drag the adapter into **Adapter Behaviour** and the rig into **Rig**.)
5. For headset use also run **Tools > AutoDirector > Add Performance Governor (headset)** and set its target fps to the headset's refresh rate.
6. Press Play (Quest Link or the Meta XR Simulator). Use **F1-F4** to force a camera, **F5** for auto/manual, **F6** to hide the overlay.
7. `ProgramOutput.targetDisplay`: `1` means the second display. In the editor, pick "Display 2" in the Game view to see it. For a streamable window, make a standalone build with a second monitor, or set it to `0` to put it on the main display.

OBS: add a "Window Capture" (or Game Capture) of the program display, then start streaming or recording.

## Recording labels and using the learned model

1. Add `MultiviewMonitor` to the AutoDirector object. Set `TelemetryLogger.gameName`.
2. A second person (the "director") sits at the PC and watches the 2x2 monitor while the player plays. They press **F1-F4** to pick the camera they would put on air. From the first key press, every tick is logged as a training label (`source: "manual"`). **F5** returns to automatic mode.
3. Logs are written to `<persistentDataPath>/AutoDirector/session_*.jsonl` (the path is printed in the Console).
4. Train with `training/train.py` (see `training/README.md`), copy `autodirector_model.json` to `Assets/StreamingAssets/`, set **Brain = Learned** (or press **F7**).
5. To improve the model: run it in Learned mode and let the director override with F1-F4 whenever it is wrong; those corrections are new labels.

Hotkeys: F1-F4 pick camera (label) | F5 auto/manual | F6 overlay | F7 rule/learned | F8 hide multiview | F9 clean program view (full window, no previews or overlay; previews stop rendering, which saves GPU).
Important: do not change camera offsets or the adapter between recording and training; the features depend on camera placement.

## Setup (Karting VR)

Import the **Karting VR integration** sample (or copy `Samples~/Karting/` into the game's `Assets/`). It compiles as its own assembly (`Capstone.AutoDirector.Karting`) that references the game's `KartGame` assembly. Then use the **Tools > AutoDirector > Karting** menu: it builds the director, spawns autopilot opponents and wires the player kart as the director's viewpoint. The player kart is the 'head' by default, so no headset is needed for testing.

## Add your own game

Subclass `GameAdapterBase`: provide `Head`, `LeftHand`, `RightHand` (hands may be null), call `Register(new Subject{...})` for things worth showing, and `Raise(GameEventType.X, subjectId, position, strength)` when something happens. Nothing else is game-specific.

## Tuning

- `DirectorProfile` weights (on `AutoDirectorController`) change what the director prefers.
- `minShotSeconds`, `margin`, `smoothingSeconds` control cut calmness. Raise them if cuts feel jumpy.
- `CameraRig`: `programHz`/`previewHz` and resolutions control GPU cost. Lower `previewHz` first.
- Camera offsets are in `ShotCamera.UpdatePose`.

## Transitions and cost

- `CameraRig.crossfadeSeconds` (default 0.35 s; 0 = hard cut): the last frame of the old camera fades out over the new one on `ProgramOutput` and in F9 clean view.
- `CameraRig.renderPreviews` is switched off automatically while the 2x2 grid is hidden.
- `PerformanceGovernor` levels: 1 previews 4 Hz, 2 previews off, 3 program 20 Hz. It never touches the player's camera.

## Known limits (v0.3)

- Scores use geometry only (visibility, framing, occlusion, events), not image content.
- The crossfade blends the old camera's frozen last frame, not a live second render.
- Speaker detection in NorthStar relies on subtitles being enabled.
- Needs real-hardware measurement of GPU cost with a headset.

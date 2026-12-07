# Karting runbook: AutoDirector with VR_Karting_Microgame (human steps)

This runbook is for you, Arfin, or whoever sits at the Mac. It takes the game repository, adds the AutoDirector package, sets up the Karting desktop scene, drives it, records labelled sessions, trains a model and runs that model back in Unity. It describes only what is in the package, the Karting sample and the game copy as they were checked on 2026-10-13. Nothing here has been run inside Unity yet, so every "Expected" line is a check to perform, not a result. `<P>` means the project folder (on the Mac: `/Users/arfinifthekhar/Documents/Claude/Projects/Capstone project`, see `06_todo_chatgpt_unity_tasks.md`). Work only in the copy under `<P>/UnityTest/`, never in the original files.

## 0. What you need

| Item | Version or note |
|---|---|
| Unity Hub | installed from unity.com |
| Unity Editor | **2022.3.37f1**, the version the game was made with (`ProjectSettings/ProjectVersion.txt`) |
| Git and Git LFS | `git lfs version` should print a version (3.4.1 was used for the check) |
| Python | 3.9 or newer, with numpy (`training/requirements.txt`) |
| Headset | not needed anywhere in this runbook |

## 1. Check the Unity version

1. Open Unity Hub > Installs and look for **2022.3.37f1**.
2. If it is there, use it. If not, Installs > Install Editor > choose 2022.3.37f1. No extra modules are needed for this runbook.
3. If only a newer 2022.3.x is installed, you can open the project with it. Unity will then offer to upgrade the project files. Write down the exact dialog text and the version you picked, and **ask a person before clicking Upgrade**.
4. If only Unity 6 is installed, do not open the game with it without a decision. That is a bigger upgrade (the game's URP, Input and ML-Agents packages may all change), so expect errors and plan extra time.

## 2. Clone the game with Git LFS

```
git lfs install
git clone https://github.com/VTXraiLab/vr_karting_microgame "<P>/UnityTest/VR_Karting_Microgame"
git -C "<P>/UnityTest/VR_Karting_Microgame" log -1 --oneline
```

- Write down the commit hash. The copy checked for this runbook was at `5663dfa Fixed steering kinda`.
- The remote in that copy is written in lowercase. GitHub names are not case-sensitive, so either spelling works.
- In that copy no files were tracked by LFS. If you see small text files that begin with `version https://git-lfs.github.com`, run `git -C "<P>/UnityTest/VR_Karting_Microgame" lfs pull`.
- In Unity Hub: Projects > Add > Add project from disk, select `VR_Karting_Microgame`, and open it with 2022.3.37f1. The first import can take a long time.

## 3. Add the AutoDirector package

1. Window > Package Manager.
2. Click **+** > **Add package from disk**.
3. Choose `<P>/AutoDirector/Packages/com.capstone.autodirector/package.json`.
4. Expected: AutoDirector appears in the list, version 0.3.0.

## 4. Import the Karting sample

1. In Package Manager, choose AutoDirector > Samples > **Karting VR adapter** > Import.
2. **Known problem:** `package.json` says the sample is at `Samples~/KartingAdapter`, but the folder on disk is `Samples~/Karting`. If the import fails or does nothing, copy the folder by hand:
   - Copy `<P>/AutoDirector/Packages/com.capstone.autodirector/Samples~/Karting` to `<game>/Assets/AutoDirectorKarting`.
   - The new folder name must not end in `~`, because Unity ignores folders like that.
3. Wait for compilation. Expected: Tools > AutoDirector > Karting shows four items (1 to 4), and the Console has no compile errors. If there are errors, go to the troubleshooting table in section 17.

## 5. Set up the desktop scene

1. Tools > AutoDirector > Karting > **1. Open desktop test scene (MainScene)**. If Unity asks to save, saving the copy is fine.
2. Tools > AutoDirector > Karting > **3. Set up this scene**.
   - Expected Console line: `[AutoDirector] Karting director added. Opponents: 3. Racing loop points: 10.`
   - If you see "No kart (ArcadeKart) in this scene", menu 1 did not open the scene. Run menu 1 again.
   - If you see "already has an AutoDirector object", the scene was set up before. Look for the existing AutoDirector object instead.
3. Select the **AutoDirector** object in the Hierarchy. It should have: CameraRig, TelemetryLogger (gameName `karting`), KartingAdapter, MultiviewMonitor, AutoDirectorController, KartingRaceSetup.
   - Menu 3 does **not** add ProgramOutput (the Display 2 output). Add it by hand only if you need that output.
   - Menu 3 does **not** add PerformanceGovernor. Menu 4 adds it, and it is meant for headsets.
4. File > Save.

## 6. First Play (desktop)

1. Press Play, then click inside the Game view so it has keyboard focus.
2. Expected: a 2x2 grid of four camera tiles, one tile outlined in green (the live camera), and an overlay at top-left reading `AutoDirector [AUTO (Rule)]`.
3. Expected in the Console: `[AutoDirector] Logging to <path>`, and, if the racing loop is found, `[AutoDirector] KartingRaceSetup: spawned 3 opponent karts.`
4. Wait for the game's countdown. The code comment in `KartingRaceSetup.cs` says the game's flow manager holds the opponents during the countdown and releases them at the start with the player.
5. Stop Play.

## 7. Drive with the keyboard

| Key | Action |
|---|---|
| W or Up | accelerate |
| S or Down | brake (at speed it also starts a drift) |
| A / D or Left / Right | steer |
| T | toggle cruise (holds the throttle without W) |

When the scene starts, KartingRaceSetup adds the keyboard driver to the player kart (`addKeyboardDriverToPlayer` is on by default). It takes over only while a driving key is held.

**Known issue to check (from reading the code, not yet seen in Unity):** after you release W with no steering held, the kart may keep accelerating. Tapping A or D once should clear it. This is check K4 in `10_karting_todo_chatgpt_unity_tasks.md`.

## 8. See the 2x2 monitor

- **F8** hides the grid, and pressing it again shows the grid.
- **F9** switches to the clean program view: only the live camera, full window, no tiles and no overlay. This is the view OBS should capture. Press F9 again to get the grid back.
- **F6** hides or shows the overlay text. **F5** switches between automatic and manual camera choice.
- **F1 to F4** force a camera: Wide, Follow, Orbit, CloseUp. Each press is a label when you record data (section 11).

## 9. Opponents and autopilot

These are the fields on **KartingRaceSetup** (on the AutoDirector object). Set them in the Inspector before you press Play.

| Field | Default | What it does |
|---|---|---|
| Opponent Prefab | `KartClassic_Player.prefab` (set by menu 3) | The kart used for opponents. The code removes the Player tag, cameras and audio listeners from each copy. |
| Opponent Count | 3 | Number of opponents, 0 to 7. |
| Grid Spacing | 5 m | Distance between opponents behind the player, along the loop. |
| Grid Side Offset | 1.8 m | Left and right offset on the grid. |
| Random Seed | 7 | Makes the opponents' pace and offsets repeatable. |
| Skill Range | 0.82 to 0.97 | Opponent pace (1 is full pace). |
| Waypoints | 10 points (from menu 3) | The racing loop, in driving order. |
| Waypoint Offset | 0 | Shifts all waypoints once at Play, then resets to 0. |
| Allow Path Recording | on | Enables F10 (lap recording). |
| Autopilot Player | off | Drives the player's kart with the autopilot. |
| Add Keyboard Driver To Player | on | Adds the keyboard driver. Turn it off when autopilot is on. |

Notes:
- **Autopilot Player is read when the scene starts.** Ticking it during Play does nothing. Tick it, then press Play.
- Opponents always use the autopilot. You do not drive them.
- If the kart faces the other way at the start, the loop is reversed automatically (Console: `racing loop reversed`).
- If a kart is stuck (slow for more than 4 seconds, after the first 10 seconds of the scene) or flipped, it is moved to the nearest point on the loop (Console: `Autopilot put <name> back on the path`).

## 10. When the racing loop looks wrong

Menu 3 fills the loop from the game's training track. The scene name decides which one: names containing Country, Mountain or Winding use those tracks, and anything else (including MainScene) uses the Oval (`OvalTrack_Training.prefab`, 10 checkpoints).

- Select the AutoDirector object. The loop is drawn as **yellow spheres and lines** in the Scene view.
- If the yellow line does not follow the road, the loop is wrong for this scene. Either record a new loop with F10 (below), or set Waypoint Offset if the whole loop is shifted by the same amount.

**Recording a loop with F10:**
1. Press Play, then press F10. Console: `Recording the racing loop: drive one full lap, then press F10 again.`
2. Drive one full lap. The recorder adds a point each time the kart has moved 8 m.
3. Press F10 again. Console: `Racing loop saved (N points): <file>`.
4. Stop Play.

**Caveat (from the code, check it):** the saved file `karting_path_<scene>.json` is read only when the scene's waypoint list has fewer than 3 points. Menu 3 fills in 10 checkpoints, so the saved loop is ignored on the next Play, even though the Console says it will be reloaded. To use the saved loop: select AutoDirector > KartingRaceSetup, set **Waypoints** size to 0, save the scene, and press Play.

F10 uses legacy input. The game already has Active Input Handling set to **Both** (checked), so F10 should work.

## 11. Record a labelled session

The label is the camera a human chooses with F1 to F4. From the first key press onward, every logged row is marked `source: manual`. Before that, rows carry the rule's choice.

**Two people (the planned method):**
1. The player drives on the keyboard.
2. The director watches the 2x2 grid and presses F1 (Wide), F2 (Follow), F3 (Orbit) or F4 (CloseUp) for whichever camera they would put on air. F5 returns to automatic.

**One person:**
1. Tick **Autopilot Player** (section 9) so the kart drives itself. Press Play.
2. Press F1 to F4 while watching the grid. Use T (cruise) only if you also drive.

**How long:** 5 minutes is enough to test that logging works. For real training data, `03_training_and_data_collection.md` asks for at least six sessions of 20 to 30 minutes.

## 12. Find the logs

- Tools > AutoDirector > **Open Log Folder** opens the log folder in Finder. Each run writes one file, `session_<date>_<time>.jsonl`.
- The Console prints the exact path when a run starts (`[AutoDirector] Logging to <path>`).
- Copy the `.jsonl` files you want to `<P>/AutoDirector/training/data_karting/` (create the folder if needed). Keep the file names.

## 13. Check the logs

```
cd "<P>/AutoDirector/training"
python3 check_log.py "<path to one .jsonl>"
```

This prints a JSON summary (rows, duration_s, sources, camera_usage, cuts_per_min, mean_shot_s, has_model_prob) followed by `OK: structurally valid` or `PROBLEMS:`. The `sources` counts should include `manual` for a session you labelled.

`check_log.py` does not count game events. To count them (Lap, Overtake, Hit, Custom, Interaction, SpeakerChanged, Teleport):

```
python3 -c "import json,sys,collections; c=collections.Counter(); [c.update(e['type'] for e in json.loads(l).get('events',[])) for l in open(sys.argv[1])]; print(c)" "<path to one .jsonl>"
```

`dataset_stats.py` is planned but **is not in the folder yet** (as of 2026-10-13). Until it exists, run `check_log.py` on each file.

## 14. Train

```
cd "<P>/AutoDirector/training"
python3 -m pip install -r requirements.txt
python3 test_pipeline.py
python3 train.py "<P>/AutoDirector/training/data_karting" --out model_karting --game karting
```

- `--game karting` keeps only sessions whose game name is `karting` (menu 3 sets that name).
- Also try `--label-lag 0`, `0.4` and `0.6`, and compare the validation loss in each `report.md` (see `03`).
- Outputs: `model_karting/autodirector_model.json` and `model_karting/report.md`. Read `report.md` before you quote any number.
- Running `evaluate.py` on the same files used for training is not independent data. Do not quote it as a result.

## 15. Run the model in Unity (Learned mode)

1. Create `<game>/Assets/StreamingAssets/` if it is missing.
2. Copy `model_karting/autodirector_model.json` into it. Keep the name exactly `autodirector_model.json`, because the controller looks for that name.
3. On AutoDirectorController, set **Brain = Learned**, or press **F7** while playing.
4. Press Play. Expected Console line: `[AutoDirector] Learned model loaded.` The overlay should read `AUTO (Learned)`.
5. If you see `Learned brain requested but no valid model was found. Using the rule-based brain.`, the file is missing or misnamed. The rule brain keeps running in that case.

To improve the model: in Learned mode, press F1 to F4 whenever it picks badly. Those key presses become new labels (section 11). Retrain on all sessions together.

## 16. VR scene note

Menu 2 opens `OvalTrackScene`, which uses the VR player prefab and is meant for a SteamVR steering wheel. Without a headset, that scene is only a check (K11 in `10_karting_todo_chatgpt_unity_tasks.md`). The Karting adapter uses the **kart** as the camera's head by default (`useKartAsHead` is on), not the headset.

## 17. Troubleshooting

| Symptom | Likely cause | Fix |
|---|---|---|
| Package Manager sample import does nothing or errors | `package.json` points at `Samples~/KartingAdapter`; the folder is `Samples~/Karting` | Copy the folder by hand to `Assets/AutoDirectorKarting` (section 4) |
| Menu says type `KartingAdapter` not found | Sample not in `Assets`, or still compiling | Copy it into Assets, wait for the compile, try again |
| Compile error: `KartGame` could not be found | The game's `KartGame.asmdef` is missing from the copy, or the sample is outside Assets | Check `Assets/Karting/Scripts/KartGame.asmdef` exists; the sample must be inside Assets |
| Compile errors about ML-Agents, Barracuda or OpenVR | The game's pinned packages (ML-Agents 2.0.1, Barracuda 3.0.0, local OpenVR tgz) | Copy the first error verbatim into the K2 evidence; do not change packages without asking |
| Menu 3: "No kart (ArcadeKart) in this scene" | Scene not open | Run menu 1 first |
| Menu 3 console: "Opponents: none (prefab missing)" | Opponent prefab moved, or LFS files missing | Check `Assets/Karting/Prefabs/KartClassic/KartClassic_Player.prefab` exists; run `git lfs pull` |
| Menu 3 console: "Racing loop points: 0" | Training track prefab not found | Check `Assets/Karting/Prefabs/TrainingTracks/`; record a loop with F10 (section 10) |
| Yellow line runs off the road | MainScene is not a named track, so the Oval checkpoints are used | Record a loop with F10, or set Waypoint Offset |
| Console: "no racing loop (waypoints), so no opponents" | No loop saved in the scene | Record one with F10, or fix the checkpoints |
| Loop recorded with F10 is ignored on the next Play | The scene already holds 10 waypoints; the saved file loads only when there are fewer than 3 | Set Waypoints size to 0, save the scene, press Play |
| W does nothing, kart never moves | Game view not focused, or keyboard driver missing | Click the Game view; check KartingKeyboardDriver is on the player kart |
| Kart keeps accelerating after W is released | Keyboard driver leaves `accelerate` on when no steering key is held (from the code; check in K4) | Tap A or D once; record it; a code fix needs approval |
| Kart jerks while you hold keys in autopilot mode | Keyboard driver and autopilot both write to the same input | Untick Add Keyboard Driver To Player |
| Ticked Autopilot Player during Play, nothing changed | The field is read only at start | Stop, tick it, press Play |
| Kart often says "put back on the path" | The loop is wrong for this track | Re-record the loop with F10 |
| Camera follows an opponent, not you | Player kart not found (no Player tag, and the flow manager not set yet) | Select KartingAdapter and set **Player Kart** to the right kart |
| No Lap events in the log (MainScene) | The desktop kart has no `Player` tag in the scene file (checked). The lap, crash and pickup triggers test for that tag | Check the kart's Tag in the Hierarchy. Changing it changes the copy, so ask first |
| No Hit events at all | `KartBounce` is not attached to any kart in this copy (checked by searching the project) | Expected for now. Record it as a known gap |
| Log folder empty, or no `.jsonl` file | Play stopped too soon, or wrong folder | Use Open Log Folder; look for `Logging to` in the Console |
| `check_log.py` prints `PROBLEMS:` | Truncated file, or a real format error | Copy the lines into the evidence; do not train on that file |
| `train.py`: no `.jsonl` files found | Wrong folder | Pass the folder that contains the `session_*.jsonl` files |
| Learned warning: no valid model found | File missing, misnamed, or built from a different feature schema | Name it exactly `autodirector_model.json` in StreamingAssets; retrain with the current scripts |
| Opening the copy asks to upgrade the project | The installed editor differs from 2022.3.37f1 | Ask a person before upgrading |
| F-keys do nothing on the Mac | Function keys are in media mode | Hold fn, or change the setting in System Settings > Keyboard (see `06`) |

## 18. Out of scope here

- Headset, Quest Link and VR frame rate: see `07_headset_checklist_for_user.md`.
- NorthStar: see phase 13 of `06_todo_chatgpt_unity_tasks.md`.
- Any change to the game's own code or assets: ask first, and keep the change in the copy.

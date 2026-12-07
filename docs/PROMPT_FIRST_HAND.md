# Prompt: get First Hand ready for VR AI Director

Paste everything inside the box into the Claude Code session that works on the teammate's First Hand project (https://github.com/islomobidov751-code/Unity-FirstHand). Run it on a **Windows PC** with Unity 2022.3.22f1, so that Claude can build and test the game. It stops after packaging. Publishing to the app's library is done by the app owner.

````text
You are working on my Unity project **First Hand** (fork of Meta's oculus-samples/Unity-FirstHand, MIT licence, Unity 2022.3.22f1, repo https://github.com/islomobidov751-code/Unity-FirstHand). I added a spectator system in `Assets/Spectator/` (namespace `NorthStar`): `ControlRoomDashboard`, `FirstHandDirector`, `AIDirectorBridge`, `StreamServer`, `SpectatorFollowCamera`, `FullTelemetryLogger`, `HandInteractionState`, plus a Python AI in `ai/`.

**Goal:** make the game work inside our team's desktop app, **VR AI Director**, and export it in the format the app needs. The app launches the game on Windows, captures the game's **main desktop window** and streams it to YouTube. It controls the game's camera director through a local named pipe. The player in the headset must see exactly what they see today.

Work on a new git branch (`vraid-integration`). Don't push or open a pull request until I say so. Never type passwords, tokens or keys yourself; ask me. Ask before deleting files. When you're done, say which checks you actually ran and which you couldn't.

## What blocks it today
1. There's no `VRAIDirectorLink`, so the app can't connect, and its packaging tool refuses the build.
2. The main window shows the control-room grid and starts in MANUAL mode. The stream must show one full-screen director shot.
3. The spectator cameras exist only in DevStreet, DevClocktower and DevHaptics. FirstLoad, DevHub, DevMixedReality and the other build scenes have none.
4. Security: all three scenes set `StreamServer.allowLan = 1` (serves `http://+:8080` to the whole network), a moderator key is committed in the scenes of a public repo, and the UDP bridge listens on all interfaces.
5. There's no Windows PC VR build.

## 1. Add the app link: `Assets/Spectator/VRAIDirectorLink.cs`
The class **must be named exactly `VRAIDirectorLink`**: the packaging tool looks for that name in the built DLLs. It must do **nothing at all** unless the environment variable `VRAIDETECTOR_PIPE` is set, so the game is unchanged when started normally.

**Start-up:** a `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]` static method creates a `DontDestroyOnLoad` GameObject with the component, only when `VRAIDETECTOR_PIPE` is set. In `Awake`, read `VRAIDETECTOR_PIPE` and `VRAIDETECTOR_TOKEN`. Disable the component if the token isn't exactly 64 characters. Set `Application.runInBackground = true` and start a background thread for the pipe.

**Pipe protocol** (UTF-8 without BOM, one JSON object per line, `\n`-terminated, lines of at most 4096 characters):
- The game is the **server**: `new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None)`, then `WaitForConnection()`. After a disconnect, loop and wait again.
- The first line from the app is `{"type":"hello","token":"<64 hex chars>"}`. Compare the token with `VRAIDETECTOR_TOKEN` in **constant time**. Reply with `{"type":"hello_ack","accepted":true}`, or `false` and drop the connection.
- Then read commands on a second thread and queue them (at most 32 queued). Apply them on the Unity main thread in `Update`. Ignore `{"type":"ping"}`, unknown types and malformed JSON without crashing.
- Commands look like `{"type":"command","kind":"LockShot","value":"Wide","number":null}`. The kinds are:
  - `LockShot`, value `Wide` / `Follow` / `Orbit` / `CloseUp`: put the dashboard in MANUAL on the mapped camera (see the mapping below).
  - `SafeView`: lock the Wide camera.
  - `Automatic`: return the dashboard to AUTO, so it follows `FirstHandDirector`.
  - `SetStyle`, value `Balanced` / `Action` / `Calm`: set `FirstHandDirector.minShotSeconds` (and `AIDirectorBridge.minShotSeconds`) to the original value / 1.2 / 4.
  - `SetMinimumShotSeconds`, number 0.5–30: set those same fields.
  - `SetSmoothing`, number 0–10 seconds: apply it to the `SpectatorFollowCamera` smoothing if such a field exists; otherwise accept it and do nothing.
- About every 125 ms, the main thread builds this telemetry line; the pipe thread sends it whenever it changes (check every ~100 ms):
  `{"type":"telemetry","data":{"Connected":true,"Ready":true,"Scene":"DevStreet","Shot":"Follow","Style":"Balanced","FrameId":1234,"ProgramFps":30.0,"Width":1280,"Height":720,"Warning":"","ProgramWindowTitle":"<Application.productName>"}}`
  - `Ready` is true only when a dashboard exists and the program camera's RenderTexture has rendered.
  - `Shot` is the app name of the camera on air.
  - `Warning` is `"Manual camera"` while the app has locked a shot, `"Spectator cameras are not in this scene"` when there's no dashboard, and otherwise empty.
  - Don't send `LocalLatencyMs`.
- Writing from one thread while another reads the same synchronous pipe can block on Windows. The app sends `ping` lines to wake it, so don't remove the reader thread.
- A working reference for this pipe code is `AutoDirector-link\VRAIDirectorLink.cs` inside https://download.vr-ai-director.workers.dev/downloads/VR-AI-Director-GameBuilder-win-x64.zip. Copy its pipe, handshake, `ReadLine` and `SameToken` code. Replace its AutoDirector parts (`AutoDirectorController`, `CameraRig`, `ShotKind`) with this project's `ControlRoomDashboard` / `FirstHandDirector`.

**Camera mapping between the app and First Hand.** Check these names against the real cameras under `SpectatorCameras` in every scene, and adjust if they differ:

| App shot | First Hand camera when locked | First Hand cameras reported as this shot |
|---|---|---|
| Wide | WIDE_FOLLOW | WIDE_FOLLOW |
| Follow | PLAYER_STABILIZED | PLAYER_STABILIZED |
| Orbit | OTS_HAND_ALT | OTS_HAND_ALT |
| CloseUp | OTS_HAND | OTS_HAND, OTS_CLOSE, CLOSE_BOTH_HANDS |

**Program output in the main window.** When the link is active, `ControlRoomDashboard` must:
- start in **AUTO** (today `manual = true` by default);
- draw **only** the selected camera, full-screen and aspect-fit on black. That's today's F1 fullscreen mode, with no grid, telemetry or export panels and no F1 / number-key toggling;
- keep the headset view untouched (the spectator cameras already render to RenderTextures with `stereoTargetEye = None`).

To do this, add small public members to `ControlRoomDashboard`, such as `public bool Manual { get; set; }`, `public bool ProgramOnly { get; set; }`, `public string LiveCameraName`, `public RenderTexture LiveTexture` and `public bool SelectCamera(string name)`. Don't use reflection. Keep the normal behaviour exactly as it is when the link isn't active. The game's main window must be **display 0** (the window the app captures); the headset view must stay as it is.

**Scene loads:** after every `SceneManager.sceneLoaded`, the link must find the dashboard and director again. `FirstHandDirector` caches the head, hands and cameras in `Start`; make sure it picks them up again after a scene load or teleport when its object persists.

## 2. Spectator cameras in every scene that's played
Read `ProjectSettings/EditorBuildSettings.asset` for the scenes in the build (FirstLoad, DevHub, DevMixedReality, DevStreet, DevClocktower, DevHaptics, …). Make sure every scene a player can reach has the spectator system: `SpectatorCameras`, `ControlRoomDashboard`, `FirstHandDirector`, `HandInteractionState` and `FullTelemetryLogger`. Do this one of two ways:
- add it to each scene with the existing editor tool (**Tools → Spectator → Create FirstHand Cameras**), or
- **preferred if it's cleaner:** make one prefab that the link spawns at runtime when the scene doesn't already have one, and that binds to that scene's `OVRCameraRig` anchors (`CenterEyeAnchor`, `LeftHandAnchor`, `RightHandAnchor`).

Either way, the camera names must match the table above. In the hub and menu scenes, a WIDE or PLAYER_STABILIZED shot is fine.

## 3. Security fixes (required)
- `StreamServer`:
  - Set `allowLan` to false in every scene.
  - When `VRAIDETECTOR_PIPE` is set, force it to `localhost` no matter what the scene says. Or don't start the web server at all when launched by the app, if that's simpler; tell me which you chose.
- Remove the committed moderator key from all scenes. Read it at runtime from an environment variable (`FIRSTHAND_MOD_KEY`) or from a file in `Application.persistentDataPath` that isn't in git. If neither is present, the moderator page stays off. Tell me the key was public, so I can treat it as leaked.
- `AIDirectorBridge`:
  - Bind its UDP listener to `IPAddress.Loopback` only, and accept packets only from 127.0.0.1.
  - The game must keep working when the Python server isn't running. It already falls back to the rule-based `FirstHandDirector`; check it doesn't spam errors or stall.
- Viewer chat must not reach the player when launched by the app with the web server off. Confirm that's the case.

## 4. Repo tidy-up (list first, ask before deleting)
List `ai/__pycache__/`, the session CSV files, any "Untitled" or scratch files and anything over 50 MB that isn't an asset, and ask me before removing any of them. Add `.gitignore` entries for `__pycache__/`, `*.pyc`, session CSVs, `Library/`, `Temp/`, `Logs/`, `Builds/` and `UserSettings/`. Keep the `ai/` server source and `README` notes.

## 5. Build for Windows PC VR
The app captures a Windows window, so this must be a **Windows x86_64 PC VR build** that runs over Quest Link, Air Link or SteamVR. A Quest APK can't be used.
1. In **Project Settings → XR Plug-in Management → Windows/Standalone**, keep the Oculus loader that's already enabled (or OpenXR with the Meta Quest Touch profile). Don't change the Android settings.
2. Hand tracking over Link needs **Meta Quest Link app → Settings → Beta → Developer runtime features** turned on. Tell me if this needs me to do it.
3. Build with **File → Build Settings → Windows, x86_64**, using all the scenes above, into an empty folder `C:\VRAID\builds\FirstHand`. Mono or IL2CPP both work. From the command line:
   `"<Unity 2022.3.22f1>\Editor\Unity.exe" -batchmode -quit -projectPath "<project>" -buildTarget Win64 -buildWindows64Player "C:\VRAID\builds\FirstHand\FirstHand.exe" -logFile C:\VRAID\builds\firsthand-build.log`
   If it fails, read the log, fix the cause and build again.
4. Start the exe on its own once. It should behave exactly as before: control room and headset view as today.

## 6. Test the link (PowerShell, headset on Link if possible)
```powershell
$exe   = "C:\VRAID\builds\FirstHand\FirstHand.exe"
$pipe  = "vraid-test-" + [guid]::NewGuid().ToString("N")
$token = -join ((1..64) | ForEach-Object { '{0:x}' -f (Get-Random -Maximum 16) })
$env:VRAIDETECTOR_PIPE = $pipe; $env:VRAIDETECTOR_TOKEN = $token; $env:VRAIDETECTOR_ADAPTER = "firsthand"
$game = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
$client = New-Object System.IO.Pipes.NamedPipeClientStream(".", $pipe, [System.IO.Pipes.PipeDirection]::InOut)
$client.Connect(60000)
$writer = New-Object System.IO.StreamWriter($client); $writer.AutoFlush = $true
$reader = New-Object System.IO.StreamReader($client)
$writer.WriteLine((@{ type = "hello"; token = $token } | ConvertTo-Json -Compress))
$reader.ReadLine()                                    # expect {"type":"hello_ack","accepted":true}
1..5 | ForEach-Object { $writer.WriteLine('{"type":"ping"}'); $reader.ReadLine() }   # telemetry, "Ready":true
$writer.WriteLine('{"type":"command","kind":"LockShot","value":"Wide"}')
$deadline = (Get-Date).AddSeconds(10)
do { $line = $reader.ReadLine() } until ($line -match '"Shot":"Wide"' -or (Get-Date) -gt $deadline)
$line                                                 # expect "Shot":"Wide" and "Warning":"Manual camera"
$writer.WriteLine('{"type":"command","kind":"Automatic"}')
$client.Dispose(); Stop-Process -Id $game.Id
```
Also check these:
- While it runs, the game window shows one full-screen director shot, not the grid. Take a screenshot.
- A wrong token gets `"accepted":false`.
- `netstat -ano | findstr ":8080 :5006"` shows only `127.0.0.1` (or nothing).
- Loading another scene (e.g. FirstLoad → DevHub → DevStreet) keeps `Ready` true, or shows the "not in this scene" warning only where you deliberately have no cameras.

## 7. Package in the app's format
Download and unzip https://download.vr-ai-director.workers.dev/downloads/VR-AI-Director-GameBuilder-win-x64.zip to `C:\VRAID\tools`, then run `vraid-gamebuilder.exe doctor` and:
```
vraid-gamebuilder.exe package "C:\VRAID\builds\FirstHand" --title "First Hand" --id firsthand --license MIT --source https://github.com/islomobidov751-code/Unity-FirstHand --out "C:\VRAID\packages\firsthand"
```
It checks that this is a 64-bit Windows Unity player that contains `VRAIDirectorLink`. It then writes the build ZIP, `build.json` and `manifest.json` to `C:\VRAID\packages\firsthand`. Fix anything it reports.

**Don't run `vraid-gamebuilder publish`.** Publishing goes to the app's shared GitHub releases and is done by the app owner. Stop here.

## Report back
- What you changed (files, and the public members added to `ControlRoomDashboard`).
- How you put the spectator system in every scene, and the final camera mapping.
- Which security option you chose for the web server, and confirmation that the moderator key is gone from the scenes.
- The step 6 results: paste the ack line, two telemetry lines, the locked-Wide line and the netstat output.
- The package folder, ZIP size and the `package` command's output.
- Anything you couldn't run or check, such as the headset test or hand tracking over Link.
````

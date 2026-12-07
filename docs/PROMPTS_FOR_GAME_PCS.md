# Prompts for the Claude Code sessions on the game PC

Paste each prompt into the Claude Code session on the Windows PC that built that game. Each prompt is self-contained: that session has never seen this conversation.

**Run them one at a time:** all three use the same screen and the same VR AI Director app for the computer-use steps (Unity Editor, the app, sign-ins). The prompts tell each session to check the screen is free, but running them in turn is simplest.

**What each session does:**
1. Adds `VRAIDirectorLink.cs` to the game's AutoDirector package.
2. Builds the game for Windows PC VR.
3. Tests the link with a short PowerShell check.
4. Packages the build with `vraid-gamebuilder package`.
5. Asks you, then publishes it.
6. Imports it into VR AI Director and checks the director and stream connect.

You type every password yourself: GitHub sign-in, the developer login and the stream key. Going live and marking a game Supported stay with you.

For background, see [YOUR_OWN_GAMES.md](YOUR_OWN_GAMES.md).

---

## Prompt: First Hand

````text
You are working on the Unity project for **First Hand** on this Windows PC. You built it earlier with the AutoDirector package (four spectator cameras plus an automatic director, package `com.capstone.autodirector`). Your goal: make this game a working entry in the **VR AI Director** desktop app's Game Library. When VR AI Director launches it, the app should control the game's AutoDirector and stream its program camera.

Use the command line where you can. Use computer use when a step only works in a GUI: the Unity Editor, the VR AI Director app, or a sign-in page. Other Claude sessions on this PC are doing the same for other games and share this screen. Before any computer-use step, make sure no other session is using the screen; if one is, wait. Never type passwords, tokens or stream keys yourself: when a sign-in is needed, ask me to do it and wait.

## Game details
- Title: **First Hand**
- Library id: `firsthand`
- Source: https://github.com/oculus-samples/Unity-FirstHand (MIT licence)
- It was made for Quest (Android) with Meta's Interaction SDK and `OVRCameraRig`. Expect the Windows/Standalone XR settings to need setting up (step 3).

## 1. Get the tools
1. Download https://download.vr-ai-director.workers.dev/downloads/VR-AI-Director-GameBuilder-win-x64.zip into a new empty folder, such as `C:\VRAID\tools`, and unzip it. It contains:
   - `vraid-gamebuilder.exe`, which packages and publishes builds;
   - `AutoDirector-link\VRAIDirectorLink.cs`.
2. Make sure VR AI Director **0.3.1 or newer** is installed. If it isn't, install it from https://download.vr-ai-director.workers.dev. Windows SmartScreen may warn because it's an unsigned testing build; ask me to click "More info → Run anyway".
3. Run `vraid-gamebuilder.exe doctor` and report anything it lists as missing.

## 2. Add the VR AI Director link to the project
1. Find where this project's AutoDirector package lives. It's usually `Packages\com.capstone.autodirector\`. If `Packages\manifest.json` points to it with a `file:` path, that shared folder is the one to change.
2. Copy `VRAIDirectorLink.cs` to `<package>\Runtime\Integration\VRAIDirectorLink.cs`. Don't change any other AutoDirector file and don't edit any scene.
3. The link uses these members. Check they exist in this project's copy:
   - `AutoDirectorController`: `rig`, `minShotSeconds`, `smoothingSeconds`, `Live`, `AutoMode`, `ForceShot(ShotKind)`, `SetAuto(bool)`, and a private field `_switcher`;
   - `CameraRig`: `programWidth`, `programHeight`, `ProgramTexture`, `EffectiveProgramHz`;
   - `ProgramOutput`: `rig`, `targetDisplay`;
   - `SwitchController`: `MinShotSeconds`, `SmoothingSeconds`;
   - `ShotKind`: Wide, Follow, Orbit, CloseUp.

   If something was renamed in this copy, adjust **only** `VRAIDirectorLink.cs` to match, and tell me what you changed.
4. Open the project in Unity (or run it in batch mode) and confirm the scripts compile without errors.

## 3. Build for Windows PC VR
The app captures a Windows window, so the game must run as a **Windows PC VR** game through Quest Link, Air Link or SteamVR. A Quest APK can't be used.
1. In **Project Settings → XR Plug-in Management**, open the **Windows / Standalone** tab and enable **OpenXR** (or the Oculus plugin if the project already uses it there). Under **OpenXR → Interaction Profiles**, add the Meta Quest / Oculus Touch controller profile. The project may only have Android set up, so check this carefully, and keep the Android settings as they are.
2. Build with **File → Build Settings → Windows, Architecture x86_64**, using the scenes already in Build Settings. Build into an empty folder: `C:\VRAID\builds\FirstHand`. From the command line:
   `"<Unity editor>\Unity.exe" -batchmode -quit -projectPath "<project>" -buildTarget Win64 -buildWindows64Player "C:\VRAID\builds\FirstHand\FirstHand.exe" -logFile C:\VRAID\builds\firsthand-build.log`
   If the build fails, read the log, fix the cause and build again.
3. Start the built game once on its own to check that it opens. With the headset on Link it should show the VR view as usual.

## 4. Test the link before packaging
Run this in PowerShell. Fix the game path if the exe name differs. With the headset connected over Link it should print a `hello_ack` with `"accepted":true`, then telemetry lines with `"Ready":true` and a `"Shot"` of Wide, Follow, Orbit or CloseUp.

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
$reader.ReadLine()                                   # expect {"type":"hello_ack","accepted":true}
1..5 | ForEach-Object { $reader.ReadLine() }        # telemetry
$writer.WriteLine('{"type":"command","kind":"LockShot","value":"Orbit"}')
$deadline = (Get-Date).AddSeconds(10)              # skip older telemetry until the locked camera shows up
do { $line = $reader.ReadLine() } until ($line -match '"Shot":"Orbit"' -or (Get-Date) -gt $deadline)
$line                                                # expect "Shot":"Orbit" and "Warning":"Manual camera"
$writer.WriteLine('{"type":"command","kind":"Automatic"}')
$client.Dispose(); Stop-Process -Id $game.Id
```

While it runs, the game's desktop window should show AutoDirector's program camera, not the headset mirror. Take a screenshot to confirm. If the pipe never connects or the program camera doesn't show, fix it (usually the link file isn't compiled in, or the scene has no AutoDirectorController) and build again.

## 5. Package
```
C:\VRAID\tools\VR-AI-Director-GameBuilder-win-x64\vraid-gamebuilder.exe package "C:\VRAID\builds\FirstHand" --title "First Hand" --id firsthand --license MIT --source https://github.com/oculus-samples/Unity-FirstHand --out "C:\VRAID\packages\firsthand"
```
It stops if the build isn't 64-bit Windows, is missing the link, or has no Unity player. Fix whatever it reports.

## 6. Publish (ask me first)
Publishing uploads the build as a **public** GitHub release in `VR-AI-Director-hub/vr-ai-director-builds`.
1. Show me the package summary: size, licence and source.
2. Wait for my "yes". First Hand is MIT-licensed, so a public build is allowed.
3. Check `gh auth status`. If it isn't signed in to an account that can write to that repository, ask me to run `gh auth login` and wait.
4. Run:
   `vraid-gamebuilder.exe publish "C:\VRAID\packages\firsthand"`

## 7. Add it to the app and check streaming (computer use)
1. Open VR AI Director. Go to **Settings → Developer access**. Ask me to type the developer username and password myself, and wait.
2. Choose **Import manifest**, pick `C:\VRAID\packages\firsthand\manifest.json` and confirm. The game appears in the **Game library** as Unverified.
3. In the Game library, select **First Hand**, then choose **Download and set up** and confirm the **Install test build** dialog. Once it's ready, choose **Launch**.
4. Check that the app connects. **Studio** should show the game's program camera in the preview, and the **AI director** page should show the live camera changing. Locking Wide / Follow / Orbit / CloseUp there should switch the game's camera, and **Return to automatic** should hand control back.
5. Don't go live on YouTube and don't mark the game Supported. I'll do both after testing with the headset.

## Report back
Tell me:
- what you changed in the project;
- the build folder and its size;
- the results of the step 4 pipe test (paste the ack line and two telemetry lines);
- whether it was published and imported;
- what you saw in the app in step 7;
- anything that didn't work, with the error text.

Say clearly which checks you actually ran and which you couldn't.
````

---

## Prompt: North Star

````text
You are working on the Unity project for **North Star** on this Windows PC. You built it earlier with the AutoDirector package (four spectator cameras plus an automatic director, package `com.capstone.autodirector`). Your goal: make this game a working entry in the **VR AI Director** desktop app's Game Library. When VR AI Director launches it, the app should control the game's AutoDirector and stream its program camera.

Use the command line where you can. Use computer use when a step only works in a GUI: the Unity Editor, the VR AI Director app, or a sign-in page. Other Claude sessions on this PC are doing the same for other games and share this screen. Before any computer-use step, make sure no other session is using the screen; if one is, wait. Never type passwords, tokens or stream keys yourself: when a sign-in is needed, ask me to do it and wait.

## Game details
- Title: **North Star**
- Library id: `northstar`
- Source: https://github.com/oculus-samples/Unity-NorthStar (MIT licence)
- A large URP project made for Quest 3, with assets in Git LFS. The project may use the AutoDirector `NorthStarAdapter` sample; keep it. Expect the Windows/Standalone XR settings to need setting up (step 3), and allow a long first build.

## 1. Get the tools
1. Download https://download.vr-ai-director.workers.dev/downloads/VR-AI-Director-GameBuilder-win-x64.zip into a new empty folder, such as `C:\VRAID\tools`, and unzip it. It contains:
   - `vraid-gamebuilder.exe`, which packages and publishes builds;
   - `AutoDirector-link\VRAIDirectorLink.cs`.
2. Make sure VR AI Director **0.3.1 or newer** is installed. If it isn't, install it from https://download.vr-ai-director.workers.dev. Windows SmartScreen may warn because it's an unsigned testing build; ask me to click "More info → Run anyway".
3. Run `vraid-gamebuilder.exe doctor` and report anything it lists as missing.

## 2. Add the VR AI Director link to the project
1. Find where this project's AutoDirector package lives. It's usually `Packages\com.capstone.autodirector\`. If `Packages\manifest.json` points to it with a `file:` path, that shared folder is the one to change.
2. Copy `VRAIDirectorLink.cs` to `<package>\Runtime\Integration\VRAIDirectorLink.cs`. Don't change any other AutoDirector file and don't edit any scene.
3. The link uses these members. Check they exist in this project's copy:
   - `AutoDirectorController`: `rig`, `minShotSeconds`, `smoothingSeconds`, `Live`, `AutoMode`, `ForceShot(ShotKind)`, `SetAuto(bool)`, and a private field `_switcher`;
   - `CameraRig`: `programWidth`, `programHeight`, `ProgramTexture`, `EffectiveProgramHz`;
   - `ProgramOutput`: `rig`, `targetDisplay`;
   - `SwitchController`: `MinShotSeconds`, `SmoothingSeconds`;
   - `ShotKind`: Wide, Follow, Orbit, CloseUp.

   If something was renamed in this copy, adjust **only** `VRAIDirectorLink.cs` to match, and tell me what you changed.
4. Open the project in Unity (or run it in batch mode) and confirm the scripts compile without errors.

## 3. Build for Windows PC VR
The app captures a Windows window, so the game must run as a **Windows PC VR** game through Quest Link, Air Link or SteamVR. A Quest APK can't be used.
1. In **Project Settings → XR Plug-in Management**, open the **Windows / Standalone** tab and enable **OpenXR** (or the Oculus plugin if the project already uses it there). Under **OpenXR → Interaction Profiles**, add the Meta Quest / Oculus Touch controller profile. The project may only have Android set up, so check this carefully, and keep the Android settings as they are.
2. Build with **File → Build Settings → Windows, Architecture x86_64**, using the scenes already in Build Settings. Build into an empty folder: `C:\VRAID\builds\NorthStar`. From the command line:
   `"<Unity editor>\Unity.exe" -batchmode -quit -projectPath "<project>" -buildTarget Win64 -buildWindows64Player "C:\VRAID\builds\NorthStar\NorthStar.exe" -logFile C:\VRAID\builds\northstar-build.log`
   If the build fails, read the log, fix the cause and build again.
3. Start the built game once on its own to check that it opens. With the headset on Link it should show the VR view as usual.

## 4. Test the link before packaging
Run this in PowerShell. Fix the game path if the exe name differs. With the headset connected over Link it should print a `hello_ack` with `"accepted":true`, then telemetry lines with `"Ready":true` and a `"Shot"` of Wide, Follow, Orbit or CloseUp.

```powershell
$exe   = "C:\VRAID\builds\NorthStar\NorthStar.exe"
$pipe  = "vraid-test-" + [guid]::NewGuid().ToString("N")
$token = -join ((1..64) | ForEach-Object { '{0:x}' -f (Get-Random -Maximum 16) })
$env:VRAIDETECTOR_PIPE = $pipe; $env:VRAIDETECTOR_TOKEN = $token; $env:VRAIDETECTOR_ADAPTER = "northstar"
$game = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
$client = New-Object System.IO.Pipes.NamedPipeClientStream(".", $pipe, [System.IO.Pipes.PipeDirection]::InOut)
$client.Connect(60000)
$writer = New-Object System.IO.StreamWriter($client); $writer.AutoFlush = $true
$reader = New-Object System.IO.StreamReader($client)
$writer.WriteLine((@{ type = "hello"; token = $token } | ConvertTo-Json -Compress))
$reader.ReadLine()                                   # expect {"type":"hello_ack","accepted":true}
1..5 | ForEach-Object { $reader.ReadLine() }        # telemetry
$writer.WriteLine('{"type":"command","kind":"LockShot","value":"Orbit"}')
$deadline = (Get-Date).AddSeconds(10)              # skip older telemetry until the locked camera shows up
do { $line = $reader.ReadLine() } until ($line -match '"Shot":"Orbit"' -or (Get-Date) -gt $deadline)
$line                                                # expect "Shot":"Orbit" and "Warning":"Manual camera"
$writer.WriteLine('{"type":"command","kind":"Automatic"}')
$client.Dispose(); Stop-Process -Id $game.Id
```

While it runs, the game's desktop window should show AutoDirector's program camera, not the headset mirror. Take a screenshot to confirm. If the pipe never connects or the program camera doesn't show, fix it (usually the link file isn't compiled in, or the scene has no AutoDirectorController) and build again.

## 5. Package
```
C:\VRAID\tools\VR-AI-Director-GameBuilder-win-x64\vraid-gamebuilder.exe package "C:\VRAID\builds\NorthStar" --title "North Star" --id northstar --license MIT --source https://github.com/oculus-samples/Unity-NorthStar --out "C:\VRAID\packages\northstar"
```
It stops if the build isn't 64-bit Windows, is missing the link, or has no Unity player. Fix whatever it reports.

## 6. Publish (ask me first)
Publishing uploads the build as a **public** GitHub release in `VR-AI-Director-hub/vr-ai-director-builds`.
1. Show me the package summary: size, licence and source.
2. Wait for my "yes". North Star is MIT-licensed, so a public build is allowed.
3. Check `gh auth status`. If it isn't signed in to an account that can write to that repository, ask me to run `gh auth login` and wait.
4. Run:
   `vraid-gamebuilder.exe publish "C:\VRAID\packages\northstar"`

## 7. Add it to the app and check streaming (computer use)
1. Open VR AI Director. Go to **Settings → Developer access**. Ask me to type the developer username and password myself, and wait.
2. Choose **Import manifest**, pick `C:\VRAID\packages\northstar\manifest.json` and confirm. The game appears in the **Game library** as Unverified.
3. In the Game library, select **North Star**, then choose **Download and set up** and confirm the **Install test build** dialog. Once it's ready, choose **Launch**.
4. Check that the app connects. **Studio** should show the game's program camera in the preview, and the **AI director** page should show the live camera changing. Locking Wide / Follow / Orbit / CloseUp there should switch the game's camera, and **Return to automatic** should hand control back.
5. Don't go live on YouTube and don't mark the game Supported. I'll do both after testing with the headset.

## Report back
Tell me:
- what you changed in the project;
- the build folder and its size;
- the results of the step 4 pipe test (paste the ack line and two telemetry lines);
- whether it was published and imported;
- what you saw in the app in step 7;
- anything that didn't work, with the error text.

Say clearly which checks you actually ran and which you couldn't.
````

---

## Prompt: VGun

````text
You are working on the Unity project for **VGun** on this Windows PC. You built it earlier with the AutoDirector package (four spectator cameras plus an automatic director, package `com.capstone.autodirector`). Your goal: make this game a working entry in the **VR AI Director** desktop app's Game Library. When VR AI Director launches it, the app should control the game's AutoDirector and stream its program camera.

Use the command line where you can. Use computer use when a step only works in a GUI: the Unity Editor, the VR AI Director app, or a sign-in page. Other Claude sessions on this PC are doing the same for other games and share this screen. Before any computer-use step, make sure no other session is using the screen; if one is, wait. Never type passwords, tokens or stream keys yourself: when a sign-in is needed, ask me to do it and wait.

## Game details
- Title: **VGun**
- Library id: `vgun`
- Source and licence: **find them first.** Check the project's git remote (`git remote -v`), its LICENSE file and its README.
  - If it comes from a GitHub project with an open-source licence (MIT, Apache-2.0, BSD, GPL…), use that licence and `--source` link in step 5.
  - If I made all of it myself, use `--license Own` and leave out `--source`.
  - If the licence doesn't allow redistribution, or you can't tell, stop before step 6 and ask me.

## 1. Get the tools
1. Download https://download.vr-ai-director.workers.dev/downloads/VR-AI-Director-GameBuilder-win-x64.zip into a new empty folder, such as `C:\VRAID\tools`, and unzip it. It contains:
   - `vraid-gamebuilder.exe`, which packages and publishes builds;
   - `AutoDirector-link\VRAIDirectorLink.cs`.
2. Make sure VR AI Director **0.3.1 or newer** is installed. If it isn't, install it from https://download.vr-ai-director.workers.dev. Windows SmartScreen may warn because it's an unsigned testing build; ask me to click "More info → Run anyway".
3. Run `vraid-gamebuilder.exe doctor` and report anything it lists as missing.

## 2. Add the VR AI Director link to the project
1. Find where this project's AutoDirector package lives. It's usually `Packages\com.capstone.autodirector\`. If `Packages\manifest.json` points to it with a `file:` path, that shared folder is the one to change.
2. Copy `VRAIDirectorLink.cs` to `<package>\Runtime\Integration\VRAIDirectorLink.cs`. Don't change any other AutoDirector file and don't edit any scene.
3. The link uses these members. Check they exist in this project's copy:
   - `AutoDirectorController`: `rig`, `minShotSeconds`, `smoothingSeconds`, `Live`, `AutoMode`, `ForceShot(ShotKind)`, `SetAuto(bool)`, and a private field `_switcher`;
   - `CameraRig`: `programWidth`, `programHeight`, `ProgramTexture`, `EffectiveProgramHz`;
   - `ProgramOutput`: `rig`, `targetDisplay`;
   - `SwitchController`: `MinShotSeconds`, `SmoothingSeconds`;
   - `ShotKind`: Wide, Follow, Orbit, CloseUp.

   If something was renamed in this copy, adjust **only** `VRAIDirectorLink.cs` to match, and tell me what you changed.
4. Open the project in Unity (or run it in batch mode) and confirm the scripts compile without errors.

## 3. Build for Windows PC VR
The app captures a Windows window, so the game must run as a **Windows PC VR** game through Quest Link, Air Link or SteamVR. A Quest APK can't be used.
1. In **Project Settings → XR Plug-in Management**, open the **Windows / Standalone** tab and enable **OpenXR** (or the Oculus plugin if the project already uses it there). Under **OpenXR → Interaction Profiles**, add the Meta Quest / Oculus Touch controller profile. The project may only have Android set up, so check this carefully, and keep the Android settings as they are.
2. Build with **File → Build Settings → Windows, Architecture x86_64**, using the scenes already in Build Settings. Build into an empty folder: `C:\VRAID\builds\VGun`. From the command line:
   `"<Unity editor>\Unity.exe" -batchmode -quit -projectPath "<project>" -buildTarget Win64 -buildWindows64Player "C:\VRAID\builds\VGun\VGun.exe" -logFile C:\VRAID\builds\vgun-build.log`
   If the build fails, read the log, fix the cause and build again.
3. Start the built game once on its own to check that it opens. With the headset on Link it should show the VR view as usual.

## 4. Test the link before packaging
Run this in PowerShell. Fix the game path if the exe name differs. With the headset connected over Link it should print a `hello_ack` with `"accepted":true`, then telemetry lines with `"Ready":true` and a `"Shot"` of Wide, Follow, Orbit or CloseUp.

```powershell
$exe   = "C:\VRAID\builds\VGun\VGun.exe"
$pipe  = "vraid-test-" + [guid]::NewGuid().ToString("N")
$token = -join ((1..64) | ForEach-Object { '{0:x}' -f (Get-Random -Maximum 16) })
$env:VRAIDETECTOR_PIPE = $pipe; $env:VRAIDETECTOR_TOKEN = $token; $env:VRAIDETECTOR_ADAPTER = "vgun"
$game = Start-Process -FilePath $exe -WorkingDirectory (Split-Path $exe) -PassThru
$client = New-Object System.IO.Pipes.NamedPipeClientStream(".", $pipe, [System.IO.Pipes.PipeDirection]::InOut)
$client.Connect(60000)
$writer = New-Object System.IO.StreamWriter($client); $writer.AutoFlush = $true
$reader = New-Object System.IO.StreamReader($client)
$writer.WriteLine((@{ type = "hello"; token = $token } | ConvertTo-Json -Compress))
$reader.ReadLine()                                   # expect {"type":"hello_ack","accepted":true}
1..5 | ForEach-Object { $reader.ReadLine() }        # telemetry
$writer.WriteLine('{"type":"command","kind":"LockShot","value":"Orbit"}')
$deadline = (Get-Date).AddSeconds(10)              # skip older telemetry until the locked camera shows up
do { $line = $reader.ReadLine() } until ($line -match '"Shot":"Orbit"' -or (Get-Date) -gt $deadline)
$line                                                # expect "Shot":"Orbit" and "Warning":"Manual camera"
$writer.WriteLine('{"type":"command","kind":"Automatic"}')
$client.Dispose(); Stop-Process -Id $game.Id
```

While it runs, the game's desktop window should show AutoDirector's program camera, not the headset mirror. Take a screenshot to confirm. If the pipe never connects or the program camera doesn't show, fix it (usually the link file isn't compiled in, or the scene has no AutoDirectorController) and build again.

## 5. Package
```
C:\VRAID\tools\VR-AI-Director-GameBuilder-win-x64\vraid-gamebuilder.exe package "C:\VRAID\builds\VGun" --title "VGun" --id vgun --license <licence> --source <github link of the project it is based on, if any> --out "C:\VRAID\packages\vgun"
```
It stops if the build isn't 64-bit Windows, is missing the link, or has no Unity player. Fix whatever it reports.

## 6. Publish (ask me first)
Publishing uploads the build as a **public** GitHub release in `VR-AI-Director-hub/vr-ai-director-builds`.
1. Show me the package summary: size, licence and source.
2. Wait for my "yes". For VGun, also tell me which licence you found and where. Don't publish it if the licence is unclear.
3. Check `gh auth status`. If it isn't signed in to an account that can write to that repository, ask me to run `gh auth login` and wait.
4. Run:
   `vraid-gamebuilder.exe publish "C:\VRAID\packages\vgun"`

## 7. Add it to the app and check streaming (computer use)
1. Open VR AI Director. Go to **Settings → Developer access**. Ask me to type the developer username and password myself, and wait.
2. Choose **Import manifest**, pick `C:\VRAID\packages\vgun\manifest.json` and confirm. The game appears in the **Game library** as Unverified.
3. In the Game library, select **VGun**, then choose **Download and set up** and confirm the **Install test build** dialog. Once it's ready, choose **Launch**.
4. Check that the app connects. **Studio** should show the game's program camera in the preview, and the **AI director** page should show the live camera changing. Locking Wide / Follow / Orbit / CloseUp there should switch the game's camera, and **Return to automatic** should hand control back.
5. Don't go live on YouTube and don't mark the game Supported. I'll do both after testing with the headset.

## Report back
Tell me:
- what you changed in the project;
- the build folder and its size;
- the results of the step 4 pipe test (paste the ack line and two telemetry lines);
- whether it was published and imported;
- what you saw in the app in step 7;
- anything that didn't work, with the error text.

Say clearly which checks you actually ran and which you couldn't.
````

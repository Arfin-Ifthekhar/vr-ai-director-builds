# VGun changed what the player sees; North Star checked (2026-11-21)

## VGun: problem confirmed and fixed
**The problem:** VGun's own director (`VGuns.Broadcast`) builds an "AI Director Panel".
- It's a world-space canvas on the PlayerHUD layer, rendered by the player's head camera, floating in front of the player.
- It shows `rig.Target`, the live picture from the AI spectator camera.
- `BroadcastConfig.ShowPanelOnStart = true`, so the panel is visible from the start.

So while playing, the player saw the director's camera angles changing inside the headset. Everything else checked out:
- The spectator camera itself uses `stereoTargetEye None` and a RenderTexture.
- The link's window camera and OnGUI only affect the desktop window.
- All layers are defined.

**Second issue:** its web viewer (`BroadcastServer`) listens on `IPAddress.Any:8080` with no password. It serves the live video and camera controls to the whole network, and triggers a firewall prompt.

**Fix:** VGun's Unity project is on a collaborator's Mac, so the shipped `Assembly-CSharp.dll` was patched with Mono.Cecil. It has exactly two changes, confirmed by decompiling before and after:
- `AIPanel.Init`: `SetVisible(BroadcastConfig.ShowPanelOnStart & !BroadcastHub.LaunchedByDirectorApp)`. The player can still open the panel with F1 or the left-stick click.
- `BroadcastServer.Start`: `new TcpListener(BroadcastHub.LaunchedByDirectorApp ? IPAddress.Loopback : IPAddress.Any, port)`.

**Checks:**
- Assembly references are unchanged. A first attempt had added `System`; it was redone, and its release `vguns-unity-vr-045ca08` was deleted.
- ILVerify finds 0 errors in the whole patched assembly.

**Published:**
- GitHub release `vguns-unity-vr-8926f00`; the download matches its sha256.
- The D1 entry was replaced; it stays Supported.
- Package in `artifacts/vgun-package-2`.

**Same fix in VGun's source, for the next rebuild:**
- In `Assets/.../Broadcast/AIPanel.cs` `Init`, use `SetVisible(BroadcastConfig.ShowPanelOnStart && !BroadcastHub.LaunchedByDirectorApp);`
- In `BroadcastServer.Start`, use `IPAddress.Loopback` when `BroadcastHub.LaunchedByDirectorApp`.

## North Star: player view not affected; web viewer fixed
North Star uses its own `AICameraDirector` assembly, not com.capstone.autodirector, with an adapted `VRAIDirectorLink`.
- All shot and program cameras use `stereoTargetEye None` and `allowXRRendering = false`, and render to RenderTextures.
- The program picture reaches only the desktop window, through `DirectorHud.OnGUI`.
- The in-headset `DirectorAddressPopup` and the UDP beacon only run when `Application.isMobilePlatform` (standalone Quest). On a PC nothing appears in the headset.
- The link handles all 6 app commands, 64-character tokens and hello_ack, and maps Wide, Follow, Orbit and CloseUp.

**Same web viewer issue:** `DirectorWebServer.Initialise` listened on `IPAddress.Any`.

**Fix:** `AICameraDirector.dll` was patched to listen on `IPAddress.Loopback` when the `VRAIDETECTOR_PIPE` environment variable is set. References are built through the game's own netstandard reference. Assembly references are unchanged, ILVerify finds 0 errors, and the decompiled diff is exactly that one line.

**Published:**
- GitHub release `northstar-9adb79d` (752 MiB); the download matches its sha256.
- D1 row `northstar` inserted as Supported. Package in `artifacts/northstar-package`.

**Source fix for the next rebuild:** in `DirectorWebServer.Initialise`, use `IPAddress.Loopback` when `Environment.GetEnvironmentVariable("VRAIDETECTOR_PIPE")` is set.

## Not verified
Neither game has been run with a headset after the patch.

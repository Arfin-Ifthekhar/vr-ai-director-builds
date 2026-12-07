# Adding your own AutoDirector games (First Hand, North Star, VGun …)

You have games in Unity with the AutoDirector package (four spectator cameras plus the automatic director). Three steps get them into the VR AI Director game library and its YouTube stream.

## 1. Add the link to each project (once)
Copy `VRAIDirectorLink.cs` into the game's AutoDirector package at `Packages/com.capstone.autodirector/Runtime/Integration/`. It ships in the Game Builder download, in the `AutoDirector-link` folder. The source copy is in `AutoDirector/Packages/com.capstone.autodirector/Runtime/Integration/`.

It is one self-contained file, and nothing in your scenes changes. It only does anything when VR AI Director launches the game. Then it:
- shows AutoDirector's program camera in the game's main window (ProgramOutput moves to display 0). The headset view does not change. VR AI Director captures this window and streams it.
- connects to the app's control pipe, so the app's **AI director** page can lock Wide / Follow / Orbit / CloseUp, return to automatic, choose Balanced / Action / Calm and change the timing. The app also shows the live camera, the scene and the frame rate.

Started on its own, outside the app, the game behaves exactly as before.

## 2. Build for Windows and package
In Unity, choose **File → Build Settings → Windows**, set Architecture to **x86_64**, and build into an empty folder. Use a PC VR setup: OpenXR with Quest Link / Air Link or SteamVR. The app captures a Windows window, so a Quest (Android) APK can't be streamed by the app.

Then run the Game Builder (`vraid-gamebuilder.exe` from the website):

```
vraid-gamebuilder package "D:\Builds\FirstHand" --title "First Hand" --license MIT --source https://github.com/oculus-samples/Unity-FirstHand
vraid-gamebuilder package "D:\Builds\NorthStar" --title "North Star" --license MIT --source https://github.com/oculus-samples/Unity-NorthStar
vraid-gamebuilder package "D:\Builds\VGun" --title "VGun" --license <its licence, or Own>
```

The package command:
- checks that the build is a 64-bit Windows Unity player that contains the link, and stops if it isn't;
- works out Mono or IL2CPP (both work) and the Unity version;
- writes `vraid-builds/<id>/output/` with the ZIP, `build.json` and `manifest.json`.

## 3. Publish and import
```
vraid-gamebuilder publish vraid-builds/firsthand/output
```
This uploads the ZIP as a GitHub release (it needs `gh auth login`) and finishes `manifest.json`. Then open VR AI Director, log in under **Settings → Developer access**, choose **Import manifest** and pick that file. The game appears in everyone's library as **Unverified**.

## Streaming it
1. Open the game in the **Game library**, then choose **Install test build** and **Launch**. The app starts the game with the session variables, the link connects, and the app picks the game window as the capture source.
2. Under **Broadcast → Stream key**, paste your YouTube stream key, then go live. The stream carries AutoDirector's program camera.
3. Once it works with a headset, mark the game **Supported** under Developer access, so every user can install it.

Publishing a new build of the same game replaces the old one, and the game goes back to Unverified.

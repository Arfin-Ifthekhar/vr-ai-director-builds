# Building games on your own PC (Game Builder)

`vraid-gamebuilder` builds open-source Unity VR games, such as First Hand and North Star, for Windows with VR AI Director built in. It uses the Unity licence already activated in Unity Hub on that PC, so no Unity password is stored anywhere.

## Needs
- Unity Hub, signed in (the free Personal licence is fine)
- git and Git LFS (`git lfs install` once)
- gh (GitHub CLI, signed in), only for publishing

Run `vraid-gamebuilder doctor` to check all of them.

## Build
```
vraid-gamebuilder build https://github.com/oculus-samples/Unity-FirstHand --install-unity
vraid-gamebuilder build https://github.com/oculus-samples/Unity-NorthStar --install-unity
```
The tool:
1. Checks the licence (open-source only), the exact commit and the Unity version.
2. Downloads the source, including Git LFS files.
3. Installs the matching Unity version through Unity Hub if it's missing.
4. Adds the VR AI Director package and builds Windows 64-bit (Mono).
5. Writes `vraid-builds/<game>/output/<game>-win64.zip`, `build.json` and `manifest.json`.

The Unity log is in `vraid-builds/<game>/unity-build.log`.

## Publish
```
vraid-gamebuilder publish vraid-builds/firsthand/output
```
This uploads the ZIP as a release in `VR-AI-Director-hub/vr-ai-director-builds` and finishes `manifest.json`. Then, in VR AI Director, open **Settings → Developer access → Import manifest** and choose that file. The game appears as **Unverified**. Test it with a headset, then mark it **Supported**. Rebuilding a game replaces the previous build, which goes back to Unverified.

Download the tool: `artifacts/VR-AI-Director-GameBuilder-win-x64.zip` (self-contained, no .NET needed). Its source is in `src/VRAIDirector.GameBuilder`.

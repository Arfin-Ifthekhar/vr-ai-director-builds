# VR AI Director build service

Builds open-source Unity VR games for Windows with [VR AI Director](https://download.vr-ai-director.workers.dev/) built in, and publishes them to the VR AI Director game library.

**How it runs:** a developer pastes a GitHub link into VR AI Director (Settings → Developer access → Build a game from GitHub). The catalog service starts `.github/workflows/build-game.yml`, which:

1. **Checks the game:** a public repository with an open-source licence (MIT, Apache-2.0, BSD, GPL…), a Unity project, and an available Unity build image for its exact editor version.
2. **Builds it:** the workflow downloads the source (with Git LFS), adds `unity-package/com.vraidirector.director` to the project and builds a Windows 64-bit Mono player with [GameCI](https://game-ci.com/). The builder writes a director profile that finds the head camera of Meta (OVRCameraRig), XR Interaction Toolkit and SteamVR rigs on its own. If a Quest-only project has VR turned on only for Android, the builder copies those VR loaders to Windows.
3. **Publishes it:** it zips the player, records SHA-256 checksums, attaches the ZIP to a release in this repository, and adds the game to the library as **Unverified**.

A developer then installs the Unverified build from the app, tests it with a headset, and marks it **Supported** so everyone can install it.

The director inside a build stays inactive unless the VR AI Director desktop app launches the game. The app passes a one-time pipe name and session token.

## Releases
Each release is a Windows build of the named open-source project at the named commit, plus VR AI Director's director package. The game keeps its own licence: see the linked source repository. The director package and build scripts here are GPL-2.0-or-later (see `LICENSE`).

## Setup (once)
Secrets: `UNITY_EMAIL`, `UNITY_PASSWORD`, `UNITY_LICENSE` and `VRAID_BUILDER_TOKEN`. Variable: `VRAID_SITE`. They are set by `backend/scripts/setup-build-service.mjs` in this repository (`cd backend && npm run setup-build-service -- <owner/repo>`).

The workflow itself must stay at `.github/workflows/build-game.yml` in the repository root (GitHub only runs workflows from there); it runs the scripts in `build-service/scripts` and copies `build-service/unity-package` into the game.

## Security
- Workflow inputs never reach a shell directly.
- The job that runs a game's own Unity code has a read-only token and no publishing token.
- Only signed-in VR AI Director developers can start builds, and the catalog limits how many run.
- Games run editor code during the build, so use a Unity account dedicated to builds.

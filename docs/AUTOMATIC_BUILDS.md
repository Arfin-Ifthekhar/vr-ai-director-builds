# Automatic game builds

Open-source Unity VR games can be built for Windows with VR AI Director built in, then published to the game library, without hand-made integration files.

## Parts
| Part | Where | Role |
|---|---|---|
| Director package | `build-service/unity-package/com.vraidirector.director` | The director runtime: same camera logic and pipe protocol as `plugins/UnityDirector`, keep them in sync. It starts itself when launched by the app, reads `StreamingAssets/vraidirector-profile.json`, and detects the head camera automatically. The editor builder sets the Mono backend, makes sure a Windows VR loader exists and builds the player. |
| Build workflow | `.github/workflows/build-game.yml` at the repository root (GitHub only runs workflows from there); it uses `build-service/scripts` and `build-service/unity-package` | Checks licence and Unity version, builds with GameCI, releases the ZIP, publishes the manifest. |
| Catalog routes | `backend/src/builds.ts` | `POST/GET /v1/creator/builds` (developer login), `POST /v1/creator/games/:id/compatibility` (developer login), `POST /v1/builder/builds/:id/status` and `POST /v1/builder/games` (builder token). Builds are stored in D1 (`migrations/0002_builds.sql`). |
| Desktop app | `MainWindow.Builds.cs`, `GamePreparationService` | Developer access: start builds, follow progress, mark games Supported. Games with `integration: "built-in"` install without loader packages, and a logged-in developer can install an Unverified build to test it. |

## Manifest
`integration` is `"bepinex"` (default; loader and plugin packages added to an existing build) or `"built-in"` (no packages; Mono or IL2CPP). A built-in game can be marked Supported without integration packages.

## Limits
- At most 3 builds run at once, and 20 a day.
- GitHub release files must be under 2 GiB.
- A Unity version needs a GameCI Windows build image.
- Builds run on free public GitHub Actions runners, up to about 5.5 hours per build.

## Setup
1. The builds repository is this repository (`Arfin-Ifthekhar/vr-ai-director-builds`, formerly `VR-AI-Director-hub/vr-ai-director-builds`; GitHub redirects the old name). A new owner can fork or transfer it.
2. Set `BUILDS_REPO` in `backend/wrangler.jsonc`, apply `migrations/0002_builds.sql` with `wrangler d1 migrations apply vr-ai-detector-catalog --remote`, and deploy.
3. Run `npm run setup-build-service -- <owner/repo>` in `backend` yourself. It asks for the Unity login, licence file and a fine-grained GitHub token (Actions: read and write on the builds repository only).

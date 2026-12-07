# VR AI Director

A Windows desktop app that streams VR games to YouTube with an **AI camera director**. While the player wears the headset, spectator cameras inside the game follow the action and the director picks the best shot. The app captures that view, previews it, records it and streams it, without changing what the player sees.

- **Download (Windows x64):** https://download.vr-ai-director.workers.dev/
- **Current version:** 0.4.11
- **Handover guide for new developers:** [HANDOVER.md](HANDOVER.md). Start here.

## What's in this repository

| Folder | Contents |
|---|---|
| `src/` | Desktop app (C# / .NET 10 / Avalonia) with an embedded libobs video engine, and the `vraid-gamebuilder` tool |
| `tests/` | xUnit tests for every project (293 tests, run on macOS or Windows) |
| `plugins/` | Director plugin for Steam games (BepInEx) and First Hand scripts |
| `build-service/` | Director package built into open-source Unity games, the AutoDirector link, and the build workflow's scripts |
| `.github/workflows/build-game.yml` | Automatic game builds on GitHub Actions |
| `backend/` | Cloudflare Worker + D1: game library, website, developer login, Google sign-in, builds |
| `scripts/`, `packaging/` | Build, installer and release scripts |
| `docs/` | Technical documents, reports, user guide and design ([index](docs/README.md)) |
| `tools/` | Build-checking and patching tools, catalog check, icon |
| `archive/` | Earlier semester work (AutoDirector, Karting, ML training, Plan B) ([index](archive/README.md)) |

**Releases** of this repository hold the game downloads used by the library (one release per game build) and the app's release files (`app-v0.4.11`).

## Quick start

```bash
dotnet build VRAIDetector.slnx -c Release      # .NET SDK 10.0.404
dotnet test tests/VRAIDetector.App.Tests -c Release
cd backend && npm ci && npm test              # Node 22.12+
```

The app's video engine, headset check and game launch run only on Windows x64. See [HANDOVER.md](HANDOVER.md#8-getting-started-build-test-and-run) for full setup, running, releasing and deploying.

## Licence

GPL-2.0-or-later (see `LICENSE`), because the app embeds libobs from OBS Studio. Third-party notices: `THIRD-PARTY-NOTICES.md`, `SOURCE-DEPENDENCIES.md`, `licenses/`. Each game in the releases keeps its own licence (see its source repository).

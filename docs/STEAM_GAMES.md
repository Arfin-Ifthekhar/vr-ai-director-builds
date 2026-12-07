# Steam games (VR AI Director 0.3.0 and later)

The game library can list PC VR games the player buys on Steam. Nothing of the game is hosted: the app finds the player's own install and adds the director to it.

## How it works
- **Catalog entry:** `integration: "steam"` with a `steamAppId`, a Unity Mono engine, no archive and no executable hash (Steam updates games). The source list is `backend/catalog/steam-games.json`; `node --import tsx backend/scripts/seed-steam-games.ts` turns it into SQL for `wrangler d1 execute vr-ai-detector-catalog --remote --file …`. Re-seeding keeps a status a developer already set.
- **Older apps:** `/v1/catalog` leaves Steam entries out unless the request has `?features=steam`. Apps from 0.3.0 send it; 0.2.0 rejects the whole catalog on an entry it cannot read.
- **Finding the game:** `SteamLibrary` reads the Steam path from the registry, the libraries from `steamapps/libraryfolders.vdf` and the install folder from `steamapps/appmanifest_<appid>.acf`. `UnityGameFolder` finds the Unity player and refuses IL2CPP builds (`GameAssembly.dll`).
- **Adding the director:** it downloads the official BepInEx 5.4.23.6 package from GitHub and `vraidetector-director-plugin-1.1.0.zip` from the website, both pinned by SHA-256. It also writes a profile with `AutoDetectHead` and `steam_appid.txt`, so Steam doesn't relaunch the game without the session variables. Existing files are never replaced: an identical file is skipped, and a different one stops the install with its name. A game that already has BepInEx 5 keeps it. Every added file is recorded in `<export folder>/<id>-steam/vraidetector-export.json`.
- **Removing:** **Remove director** deletes only the recorded files. It deletes the `BepInEx` folder only when VR AI Director installed the loader and no other plugins are left.
- **Launching:** the app checks the game is still Mono with the plugin present, starts Steam if it isn't running, then starts the game directly with the director pipe variables.
- **Plugin 1.1.0:** a new `AutoDetectHead` profile option follows `Camera.main`, then a `CenterEye` camera, then any camera rendering to the headset.

## Status
All six games are **Unverified**: none has been run with the director on a headset. A developer can install them in testing mode, then mark each one **Supported** under Developer access.

## Downloading
Each card shows whether the game is installed in Steam on this PC (checked again every 10 seconds). If it isn't, **Get it in Steam** opens the game's store page in the Steam app (`steam://store/<appid>`). There the player chooses Install if their Steam account owns the game, or buys it if not. The app doesn't call `steam://install` directly: for a game the account doesn't own, Steam answers that with a "No licenses" error. Without Steam on the PC, the store page opens in the browser instead.

# Steam store page and library refresh (2026-11-20, released in 0.4.3)

## Intent
Two problems seen on the Windows PC with 0.4.2:
- Choosing **Download with Steam** for VTOL VR made Steam show "An error occurred while installing AppID 667970: No licenses". The app called `steam://install/<appid>`, and Steam answers that with "No licenses" when the signed-in account doesn't own the game. The old code comment assumed Steam would show the store page instead. It doesn't.
- VGun was added to the live library while the app was open, but the library still said "6 games". The app loaded the library only at start-up.

## Summary
- The Steam button is now **Get it in Steam** and opens `steam://store/<appid>` in the Steam app. That page offers Install when the account owns the game, or Buy when it doesn't. A message explains this. Without Steam, the browser store page opens as before.
- Opening the Game library reloads the list in the background when the loaded copy is over a minute old, or when it came from the offline cache. The selected game is kept by its ID. A failed reload leaves the list as it was.

## Files
- `src/VRAIDetector.App/MainWindow.SteamGames.cs`: `DownloadWithSteamAsync` uses `steam://store/`, then shows a message.
- `src/VRAIDetector.App/MainWindow.LibraryReference.cs`: button label and two captions.
- `src/VRAIDetector.App/MainWindow.cs`: `Navigate` calls the new `RefreshCatalogIfStaleAsync` for "library".
- `docs/STEAM_GAMES.md`: describes the new button.
- Tests:
  - `tests/VRAIDetector.App.Tests/SteamLibraryUiTests.cs`: label updated.
  - `tests/VRAIDetector.App.Tests/LiveLibraryUiTests.cs`: new test `Opening_the_library_again_shows_games_added_since_the_app_started`. It fails without the fix.
  - New fixture `tests/VRAIDetector.Services.Tests/Fixtures/live-catalog-2026-11-20-vgun.json`, linked in the App.Tests csproj.
- Originals: `.features/originals-2026-11-20/before-steam-store-refresh.tgz`.

## Verified
- App tests: 40 passed.
- Services tests: 73 passed, 1 skipped.
- GameIntegration tests: 78 passed.
- Not checked on Windows: the `steam://store/` link opening inside the Steam app.

## Removal
1. Restore the three source files from the tgz.
2. Revert the label in SteamLibraryUiTests.
3. Delete the new test, the fixture and its csproj line.
4. Revert the paragraph in docs/STEAM_GAMES.md.

## Follow-up: readable disabled buttons and a developer login shortcut (same day)
- **Problem:** on the PC, VGun's setup panel showed a blank button. It was "Download and set up", disabled because VGun is Unverified and nobody was logged in as a developer. The theme greys a disabled button's background, so the white label of a primary button disappeared.
- **`src/VRAIDetector.App/Ui.cs`:** a disabled button's label now turns grey.
- **`MainWindow.LibraryReference.cs`:** for an Unverified game with no developer logged in, the caption says where to log in, and a **Developer login** button opens Settings → Developer access.
- **Test:** `LiveLibraryUiTests.Unverified_game_shows_a_readable_disabled_button_and_the_developer_login`. It fails with the old Ui.cs.
- **Originals:** `.features/originals-2026-11-20/before-disabled-button.tgz`.
- **Verified:** App tests, 41 passed.

## Released as 0.4.3 (2026-11-20)
- **Version bump:** files changed from 0.4.2 to 0.4.3. The originals are in `.features/originals-2026-11-20/before-0.4.3-bump.tgz`.
- **Tests before building:** App 41 passed, Services 73 passed (1 skipped), GameIntegration 78, Media 28, GameBuilder 19, backend 55.
- **Build:** `verify-release.py` passed.
- **Installer:** sha256 `bd29d1a8…fdac`, 72,986,558 bytes.
- **Downloaded back from the live site:** the installer, the DeveloperKit (309,438,499 bytes) and the Game Builder all match SHA256SUMS. `/v1/app-release` reports 0.4.3.

# Game setup progress and ready notice (2026-11-19)

**Intent.** Show real progress while a game goes through the setup pipeline, and tell the player when it's ready.

**Summary.** `GamePreparationService` reports every stage with a fraction through a throttled `StageReporter` (150 ms, final update always sent): download/copy by bytes, verify by bytes hashed, unpack by entries, Steam copy by files; player-friendly messages. The app shows a step checklist with an overall weighted percentage, size and time left, a status-bar percentage, a bell notification and a "ready" dialog with Launch now.

## Layers
- GameIntegration: `GamePreparationService.cs` (StageReporter, CopyBounded/Verify/Extract progress, messages).
- App: `MainWindow.Pipeline.cs` (new), `PrepareGameAsync`, Library panel, bell and Notifications dialog.
- Tests: `PreparationTests.Reports_every_step...`, `PlayerJourneyUiTests.Setup_progress...`.

## Removal
Restore `GamePreparationService.cs`, `MainWindow.StudioLibrary.cs`, `MainWindow.LibraryReference.cs`, `MainWindow.TopActions.cs` from the snapshot and delete `MainWindow.Pipeline.cs`.

# Also in this change set: UI audit fixes
- Library: setup panel moved above the game list, selected card outlined, readable engine names, "Add game" only for developers, clearer setup wording ("Set up this game", "Download and set up", "Use a ZIP on this PC"); Steam text no longer says Steam must already be running.
- Studio: Get started checklist (`MainWindow.GettingStarted.cs`, `AppPreferences.HideGettingStarted`); workspace guide text updated.
- Sessions: only the running session is Active; unfinished old records show "—".
- Director commands omit null fields (`DirectorPipeClient.CommandJson`), so Unity's JsonUtility always reads them. Proved with `AutoDirectorLinkSimulationTests`, which run the real VRAIDirectorLink.cs against the app's client.
- `UiAuditTests` renders every page and tab at 1440/860/600 px and checks overflow, clipped text, unlabeled buttons and placeholder text.

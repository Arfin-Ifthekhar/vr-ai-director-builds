# Google sign-in and YouTube Live setup

**Intent.** Let a streamer sign in with Google and create, start and end a YouTube live event without leaving the app. Only Google's own sign-in page opens in the browser, as Google requires.

**Summary.** A new `IYouTubeLiveService` handles OAuth 2.0 for installed apps (system browser, loopback redirect on 127.0.0.1, PKCE S256, random state) and calls the YouTube Data API v3 (`liveBroadcasts.insert/bind/transition`, `liveStreams.insert`). The refresh token is stored with DPAPI. Broadcast → YouTube tab: an account card plus a live event form. Go live uses the event's RTMPS destination; End stream completes the event.

## Layers
- Core: `Contracts.cs` gains `IYouTubeLiveService` and its records, `AppServices.YouTube`, and default `ISettingsStore` Google token methods.
- Services: `YouTubeLiveService.cs` (new); `LocalSettingsStore.cs` (protected token file `google-refresh-token.protected`); `AppBootstrap.cs` reads `googleOAuthClientId` and `googleOAuthClientSecret` from appsettings.json.
- App: `MainWindow.YouTube.cs` (new); `MainWindow.BroadcastReference.cs` (tabs YouTube / Stream key / Output); `MainWindow.Controls.cs` (go live and end stream); `MainWindow.GoLiveReview.cs`; `MainWindow.TopActions.cs` (Account dialog); `MainWindow.cs` (fields, restore on start, end the event on close); Studio and Health destination text.
- Tests: `tests/VRAIDetector.Services.Tests/YouTubeLiveServiceTests.cs` (13) and `tests/VRAIDetector.App.Tests/YouTubeAndShellUiTests.cs` (YouTube flow plus shell checks).
- Docs/build: `docs/YOUTUBE_SIGN_IN.md`, copied into releases by `scripts/build-release.sh`.
- Not touched: the backend (Google is called directly from the desktop app), the media engine (it already takes any `StreamDestination`), and the Unity plugin.

## Risks and coupling
- Needs a Google Cloud "Desktop app" OAuth client in appsettings.json. Without one the UI shows "not set up", and the stream key path still works.
- An OAuth consent screen in Testing mode allows only listed test users, and their tokens expire after 7 days. Public use needs Google verification for the `youtube` scope.

## Removal procedure
1. Delete `src/VRAIDetector.App/MainWindow.YouTube.cs`, `src/VRAIDetector.Services/YouTubeLiveService.cs`, both test files above, and `docs/YOUTUBE_SIGN_IN.md`.
2. Restore the snapshots in `.features/google-sign-in-and-youtube-live-setup.originals/` over the same paths. They were taken after the rename to VR AI Director, so the rename survives. Then re-apply any later edits to those files, such as UI consistency or developer-access text, by diffing first.
3. Remove `YOUTUBE_SIGN_IN.md` from the docs list in `scripts/build-release.sh`, and the YouTube sentence in `docs/UI_IMPLEMENTATION.md`.
4. Run all four `dotnet test` suites, then `scripts/build-release.sh` with `LANG=en_US.UTF-8`.

## What removal will not undo
- `%LOCALAPPDATA%\VR AI Detector\google-refresh-token.protected` on users' PCs. Delete it, or have users sign out first, which also revokes the token at Google.
- Live events already created on users' YouTube channels.

## Removed — 2026-11-18
The user dropped automatic YouTube setup in favour of pasting a stream key.
- Deleted `YouTubeLiveService.cs`, `MainWindow.YouTube.cs` (its browser and icon helpers moved to `MainWindow.Links.cs`), `YouTubeLiveServiceTests.cs`, `docs/YOUTUBE_SIGN_IN.md`, `docs/GOOGLE_VERIFICATION.md`, `backend/src/legal.ts` and the /privacy and /terms routes.
- Removed the YouTube parts of the contracts, settings store, bootstrap, appsettings.json, MainWindow, Controls, GoLiveReview, TopActions, Studio and Health. `Contracts.cs`, `LocalSettingsStore.cs` and `AppBootstrap.cs` now differ from the pre-feature backup only by the product rename.
- Broadcast now has two tabs: "Stream key" (steps for YouTube Studio, paste and save, remove) and "Output".
- Google Cloud project `vr-ai-director` (OAuth client, consent screen, YouTube API) is to be shut down in the console. `.private/google-oauth-client.json` is deleted.
- The UI tests were renamed to `ShellUiTests.cs`, with a stream key page test instead of the YouTube flow tests.
- Not undone: nothing was deployed and nobody signed in, so there are no tokens on any PC and no events on any channel.

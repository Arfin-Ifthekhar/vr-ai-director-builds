# Desktop UI implementation

`src/VRAIDetector.App` is a native Avalonia 11 desktop application. Its composition root is `VRAIDetector.Services.AppBootstrap.Create()`, which supplies the six Core service interfaces through `AppServices`.

The native layout follows the approved Prism concept while using the name **VR AI Director**. See [UI_PARITY.md](UI_PARITY.md) for a capture-by-capture mapping of all 39 reference screens and the explicit prototype-only boundaries.

## Navigation and workflow

- **Studio** shows the selected prepared game, real director connection and telemetry, a native Windows preview child HWND, shot controls, and retry/stop actions. Capture window discovery retries for five seconds after launch. It matches a reported process ID when available; when native targets omit IDs, it matches the launched executable name only if unique and asks the user to choose among multiple matching windows.
- **Game library** reads the live or cached catalog, shows compatibility clearly, searches published entries, prepares a supported game from its original download or a local archive, and opens/launches exported games. An empty catalog is the normal initial state.
- **AI director** sends style, smoothing, minimum duration, automatic and safe-view commands only when the authenticated plugin reports ready. Local named presets store style, smoothing and minimum shot length and apply those three supported commands to a connected director.
- **Audio mixer** shows discovered input devices, sends independent source gain/mute controls, and shows meters only when supplied by the media engine. Four microphone processing filters default off, apply to the current microphone through the embedded engine, and persist after successful application.
- **Broadcast** uses a protected local stream key from `ISettingsStore`, sends RTMPS to the embedded engine, and starts/stops local recording. Live/recording buttons require a ready preview and hardware encoder.
- **Sessions** reads persisted local records and can remove an ended session record after confirmation, leaving recording and game files intact. **System health** shows actual component diagnostics; unavailable metrics are labeled unavailable and unmeasured local latency remains unverified.
- **Settings** persists folders, catalog/RTMPS endpoints and accessibility choices. Creator access is limited to login, logout and Add game; the server validates all add requests. Add game accepts up to eight integration packages with per-package hash, HTTPS URL, destination and size limit (1–8192 MiB). Changing the catalog URL clears the creator session and attempts logout against the original catalog, so credentials are never reused at a different host.

Search, notifications and profile actions in the top bar use actual catalog/service/session data. Camera management, go-live review, session reports and the manual workspace guide use the same pearl glass dialog design. Broadcast streams with a YouTube stream key the user copies from YouTube Studio (Create → Go live → Stream) and pastes in the app. The key is saved with Windows DPAPI and sent to YouTube's RTMPS server.

Native preview creates a child HWND only on Windows and passes it to `IMediaEngine.AttachPreview`. The media engine reports program readiness independently of that display HWND, so opening Broadcast does not disable a running capture. On macOS the Studio explains that native capture requires Windows. The interface uses 40% transparent (60% opaque) pearl glass surfaces, opaque text, black regular controls and red warnings/live/destructive accents. The reduced-transparency preference switches surfaces to opaque white. Navigation remains available at narrow widths; Ctrl+1 through Ctrl+8 switch pages, Escape cancels active work, and controls are in keyboard tab order.

Telemetry updates visible Studio labels and director button availability in place. Closing the window cancels active work, then waits for bounded stream and recording stop, director disconnect, session persistence and media disposal before allowing the window to close.

## Build and hardware boundary

Build with `.tools/dotnet/dotnet build src/VRAIDetector.App/VRAIDetector.App.csproj`. The UI can be smoke tested on macOS, but native preview, Windows device enumeration, game capture, hardware encoding and RTMPS need Windows hardware for acceptance. The application does not synthesize FPS, latency, audio levels, a connected director, or a creator login.

Automated checks: `.tools/dotnet/dotnet test tests/VRAIDetector.App.Tests/VRAIDetector.App.Tests.csproj` verifies output readiness, supported-game preparation, capture-target identity/ambiguity, non-finite metrics, preset command mapping, incremental telemetry updates and shutdown ordering. The headless test renders actual Avalonia frames; set `VRAID_UI_SCREENSHOT_PREFIX=/tmp/vraid-native` to save all eight main pages plus Director Presets and Audio Processing at their approved reference dimensions, or `VRAID_UI_SCREENSHOT_WIDTH=780` for compact layout captures. `.tools/dotnet/dotnet test tests/VRAIDetector.Services.Tests/VRAIDetector.Services.Tests.csproj` exercises manifest security, settings persistence, protected secrets, catalog HTTP flows and offline cache validation.

## Known integration points

The game launch contract exposes launch but not stop. The UI stops only the process ID returned by the launcher and disconnects the director. A future launch-service stop API would centralize process lifetime management. Recording folder, bitrate and media runtime changes take effect after app restart because media initialization happens once at startup; the export folder changes immediately and the RTMPS server changes on the next stream.

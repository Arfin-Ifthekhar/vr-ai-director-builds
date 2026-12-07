# Native UI parity with the approved Prism concept

Reference: `deliverables/prism-ui/screens/01_studio.png` through `39_accessibility.png`, plus the approved `prism-studio.html`. The native product is named **VR AI Director**. Screens from the concept contain simulated games, footage, accounts, devices and measurements; the native application shows only service data. A fresh installation therefore renders the illustrated empty game state and unavailable measurements.

The headless Avalonia capture test renders the real `MainWindow` at the reference width of 1536 pixels and each reference page height. Run `VRAID_UI_SCREENSHOT_PREFIX=/tmp/vraid-native .tools/dotnet/dotnet test tests/VRAIDetector.App.Tests/VRAIDetector.App.Tests.csproj --filter FullyQualifiedName~Empty_studio_renders_and_telemetry_does_not_rebuild_page` to produce eight page captures. Set `VRAID_UI_SCREENSHOT_WIDTH=780` to inspect the compact layout. These captures use local services and contain no painted mock application screenshot.

| Capture | Native location and behavior | Status |
| --- | --- | --- |
| 01 Studio | Program preview, director inspector, destination, audio, camera angles, metrics and floating dock. Windows HWND preview attaches to embedded media engine. | Native; empty game illustration labeled |
| 02 Game library | Published catalog cards, search, verified preparation, export and launch. Empty catalog uses two illustrated action cards. | Native |
| 03 AI director | Style choices, automatic direction, smoothing, shot length and actual decision history. | Native; only connected controls send commands |
| 04 Camera rules | Wide, Follow, Orbit and CloseUp shot locks and return to automatic. | Native; plugin profile owns geometry |
| 05 Behavior | Smoothing 0–10 seconds, minimum shot 0–30 seconds, safe view. | Native |
| 06 Presets | Local named presets save style, smoothing and minimum shot length. Applying a preset sends the three supported commands to a ready director; presets can be deleted locally. | Native |
| 07 Audio mixer | Two source cards, measured meters, gain and mute, master status. | Native; meters unavailable without engine data |
| 08 Devices | Real discovered devices and microphone selection. | Native |
| 09 Processing | Four microphone filters can be enabled independently. Changes apply to the embedded media engine before preferences are saved; filters default off and apply to the selected microphone. | Native; Windows media runtime required |
| 10 Broadcast | Protected stream key, RTMPS destination, program summary and go-live action. | Native; no YouTube metadata API |
| 11 Output | Encoder, preview and local recording controls. | Native |
| 12 YouTube channel | YouTube destination tab manages a protected RTMPS key. OAuth/channel linking is not claimed. | Functional RTMPS equivalent |
| 13 Sessions | Persisted local session table and report action. | Native |
| 14 Empty states | Library and Sessions show actionable empty views; no sample games or sessions are inserted. | Native |
| 15 System health | Actual preview, FPS, latency, device and pipeline status; unavailable values stay unavailable. | Native |
| 16 Settings | Catalog URL, RTMPS server, bitrate and local accessibility settings. | Native |
| 17 Appearance | Light-only pearl glass, 40% transparent surfaces, reduce-transparency/motion and large-text switches. | Native |
| 18 Shortcuts | Ctrl+1–8 page navigation, Ctrl+K search and Esc cancellation are listed. | Native |
| 19 Storage | Export, recording and runtime folders persist. Export updates immediately; recording/runtime require restart. | Native |
| 20 Account | Server-verified creator login/logout and Add game. YouTube account OAuth is absent. | Native creator access |
| 21 Screen map | Prototype navigation inventory. The app's sidebar and dock provide the real navigation. | Prototype-only, excluded |
| 22 Design system | Prototype component gallery. Components are used directly throughout the app. | Prototype-only, excluded |
| 23 Onboarding | Three-step workspace guide, available from Settings → General. It describes the real workflow and never simulates account linking. | Native manual guide |
| 24 Preflight | Go-live review checks actual director, preview, encoder and key states and labels latency unverified when needed. | Native |
| 25 Connect | Studio displays connection and capture phases, retries window discovery and offers Stop game. | Native |
| 26 Camera sheet | Studio Manage opens a four-angle sheet. Geometry controls are explained as plugin-profile owned. | Native supported controls |
| 27 Network interruption | Service errors and catalog offline/cache notices appear in Notifications and System health. No interruption is simulated. | Native error handling |
| 28 Device missing | Audio Devices and System health show actual discovery failures and Windows requirement. | Native error handling |
| 29 Performance warning | System health reports measured FPS/CPU and failed service states. A lighter-preset action is omitted because the plugin has no such command. | Honest diagnostic equivalent |
| 30 End stream | End stream requires confirmation and awaits media output stop. | Native |
| 31 Delete session | An ended session's report offers confirmed deletion of its local history record. Recordings and game exports remain on disk. | Native |
| 32 Go live | Go-live review displays actual prerequisites and starts embedded RTMPS only after confirmation. | Native |
| 33 Live Studio | Live state, red accent and output status are driven by media statistics. | Native; Windows acceptance pending |
| 34 Session report | Details opens a report from the persisted session record, including duration, status, recording path and error. | Native |
| 35 Notifications | Bell opens actual service alerts and media diagnostics, or an explicit empty state. | Native |
| 36 Profile | Avatar opens creator session status and login/logout/settings actions. | Native |
| 37 Search | Top bar and Ctrl+K search pages and published catalog games. | Native |
| 38 Compact | Narrow widths collapse the sidebar; Studio inspector stacks and camera angles use two columns. | Native |
| 39 Accessibility | Keyboard labels and focus, large text, reduced transparency and reduced motion preferences. | Native |

## Visual and runtime boundaries

The shell, sectioned navigation, reference icon family, two-column Studio, card sizes, floating dock, tabs, typography rhythm, red live/warning accents and light pearl palette follow the approved capture. Alpha 153 gives surfaces 60% opacity and **40% transparency**. Text and icons remain opaque. The window remains resizable and scrolls content without clipping controls.

The code-native landscape illustration only decorates an empty state. It is explicitly labeled **NO GAME PREVIEW · ILLUSTRATION** or **NO PROGRAM FOOTAGE**. The catalog begins empty, a creator publishes up to eight hash-verified integration packages per game, and only a supported manifest can be prepared. Windows is required for native game capture, device enumeration and embedded libobs output. Final gameplay, native preview, hardware encoding and stream acceptance require the user-supplied Windows game build and hardware.

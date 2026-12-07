# Show libobs's own start-up errors in System health (2026-11-20, released in 0.4.6 on 2026-11-21)

## Problem
0.4.5 fixed the missing slash in the data path. The Windows PC still says the video engine isn't ready. The only message so far was "D3D11 video initialization failed (libobs code -1)". In libobs 33, code -1 (OBS_VIDEO_FAIL) can mean several things:
- creating the D3D11 device failed;
- a shader effect failed to compile;
- opening the video output failed;
- GPU conversion or textures failed.

libobs logs the real reason, but the app's log handler threw every line away.

## Change
- **`EmbeddedMediaEngine.NativeLog` (replaces `SuppressNativeLog`):**
  - Keeps libobs error and warning lines (level ≤ 200), only while `InitializeAsync` runs.
  - At most 40 lines, each cut to 240 characters, and scrubbed.
  - Lines are formatted with msvcrt `_vsnprintf`, because a va_list on Windows x64 is a pointer.
  - Everything after start-up is still dropped, because modules can include credentials.
- **Failed start:** the message now ends with "libobs reported: …", the last 6 lines. System health shows it under Diagnostics.
- **`NativeObs._vsnprintf`:** new P/Invoke.

## Tests
`tests/VRAIDetector.Media.Tests/StartupLogTests.cs`: start-up errors and warnings are kept; info lines and lines from before or after start-up are not. The old code had no such output, so the test can't be run against it.

## Originals
`.features/originals-2026-11-20/before-libobs-startup-log.tgz`

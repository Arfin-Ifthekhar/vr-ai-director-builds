# Third-party software and source

VR AI Director source is provided under GPL-2.0-or-later. The Windows app links to unmodified libobs. The release includes its license and ships the corresponding app source separately as `VR-AI-Detector-Source-0.1.0.zip`. Preserve these notices when redistributing. This build includes no commercial game binaries or Unity Editor.

| Component | License / source |
|---|---|
| OBS Studio/libobs 33.0.1 and selected Windows modules | GPL-2.0-or-later; https://github.com/obsproject/obs-studio/tree/33.0.1 . Binary/source provenance and hashes are in `media-runtime/RUNTIME_SOURCE.txt`. |
| OBS bundled FFmpeg, x264, librist, SRT, zlib, curl, pthread components | Upstream FFmpeg build licenses include GPL components; the matching OBS dependency source archives, recipes, patches and license copies accompany this delivery in VR-AI-Detector-SourceDependencies-0.1.0.zip; provenance is recorded in its manifest. |
| Avalonia 11.3.23 | MIT; https://github.com/AvaloniaUI/Avalonia/tree/11.3.23 |
| .NET 10 runtime | MIT and third-party notices; https://github.com/dotnet/runtime . Included runtime `LICENSE.txt` / `THIRD-PARTY-NOTICES.txt` are retained under `licenses/dotnet/` by the release builder. |
| Skia / HarfBuzz via Avalonia dependencies | BSD/MIT and upstream notices; https://github.com/mono/SkiaSharp and https://github.com/harfbuzz/harfbuzz |
| BepInEx 5.4.23.6 runtime loader | LGPL-2.1; https://github.com/BepInEx/BepInEx/tree/v5.4.23.6 . The loader is not bundled in the desktop delivery. A game manifest downloads its verified original archive directly from upstream when preparing a compatible game. |
| Unity engine reference assemblies | Build-time only; not packaged as game/engine runtime. Game owners supply their compatible Unity player build. |
| Microsoft Visual C++ x64 Redistributable 14.44.35211.0 | Microsoft software terms apply. Setup carries Microsoft's signed installer `vc_redist.x64.exe` unchanged, as Microsoft's redistribution terms allow (https://learn.microsoft.com/en-us/cpp/windows/redistributing-visual-cpp-files), and runs it from its temporary folder only when the PC needs it. It is not installed with the app, and no unpacked MSVC DLLs are redistributed; see https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist/ . |
| NSIS 3.13 installer engine | zlib/libpng license; https://nsis.sourceforge.io/License . Installer generated with unmodified official package. |

The app does not start OBS Studio or communicate through obs-websocket. Its internal OBS capability and recording helpers remain part of the embedded media engine.

The delivery includes `VR-AI-Detector-SourceDependencies-0.1.0.zip` with SHA-verified OBS and its configured media dependency sources, build recipes and patches. Keep this archive available alongside the executable and application source when transferring the testing package. Do not discard component licenses or source provenance.

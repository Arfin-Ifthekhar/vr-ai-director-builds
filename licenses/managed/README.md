# Managed and graphics runtime notices

These are unmodified license and notice texts for the Windows app's managed and graphics dependencies. The release builder copies this directory into the installed app's `licenses/managed` directory.

| Files | Package or upstream origin |
|---|---|
| `Avalonia-11.3.23-LICENSE.md`, `Avalonia-11.3.23-NOTICE.md` | Avalonia source at commit `03bd7e694d8ae1247663b8a9a36f536f785c2bd3`, the commit recorded in the locally restored `Avalonia` 11.3.23 NuGet `.nuspec`; [licence.md](https://github.com/AvaloniaUI/Avalonia/blob/03bd7e694d8ae1247663b8a9a36f536f785c2bd3/licence.md), [NOTICE.md](https://github.com/AvaloniaUI/Avalonia/blob/03bd7e694d8ae1247663b8a9a36f536f785c2bd3/NOTICE.md). The NuGet package declares MIT but does not contain its license text. |
| `Avalonia-ANGLE-Windows-LICENSE.txt` | `Avalonia.Angle.Windows.Natives` 2.1.25547.20250602 `LICENSE` from the local NuGet cache. |
| `SkiaSharp-HarfBuzzSharp-LICENSE.txt`, `SkiaSharp-HarfBuzzSharp-THIRD-PARTY-NOTICES.txt` | `SkiaSharp.NativeAssets.Win32` 2.88.9 and `HarfBuzzSharp.NativeAssets.Win32` 8.3.1.1 from the local NuGet cache. Both packages contain byte-identical copies of these two files; one copy of each is retained here. The third-party notice includes the native Skia/HarfBuzz dependency notices. |
| `DotNet-Runtime-10.0.15-LICENSE.txt`, `DotNet-Runtime-10.0.15-THIRD-PARTY-NOTICES.txt` | `Microsoft.NETCore.App.Runtime.win-x64` 10.0.15 from the local NuGet cache used by the self-contained Windows publish. |

Each upstream text remains intact. The versions should be rechecked if the application's NuGet or self-contained .NET runtime versions change.

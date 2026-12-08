# Game build patch tools (2026-11-26/27)

Small tools used to check and patch teammates' Unity builds before publishing them to the game library.
Build any of the C# tools with the project SDK: `DOTNET_ROOT=../../.tools/dotnet ../../.tools/dotnet/dotnet build -c Release -o out`.

- `dc/` — decompiler (ICSharpCode.Decompiler). `dotnet out/dc.dll <dll>` lists types; `dotnet out/dc.dll <dll> <Type>` prints one.
- `nspatch/` — North Star: DirectorWebServer listens on Loopback instead of Any when VR AI Director launched the game.
- `vgpatch/` — VGun (Unity 2020.3): points the link's NamedPipeServerStream at VRAIDirectorPipe (VRAIDirector.LinkPipe.dll,
  compiled from the `<vraidirector-pipe>` section of build-service/AutoDirector-link/VRAIDirectorLink.cs).
  Since 2026-12-07 it also applies the two fixes first patched into 8926f00 (never put in the teammate's source):
  BroadcastServer listens on Loopback and AIPanel stays hidden when VR AI Director launched the game (skipped if present).
  After patching, copy VRAIDirector.LinkPipe.dll into `<Game>_Data/Managed` AND add it to `<Game>_Data/ScriptingAssemblies.json`
  (append "VRAIDirector.LinkPipe.dll" to `names` and 16 to `types`), as in every published VGun build.
- `fhpatch/` — First Hand fe85757: StreamServer.Start returns when launched by the app; DirectorWebServer uses Loopback then.
- `rzip.py` — list or read files inside a remote zip (HTTP range requests) without downloading it.
- `u16.py` — search UTF-16 string literals in a .NET assembly.
- `frames.swift` — contact sheets from a screen recording; `pdfpages.swift` — render PDF pages to PNG.
- `catalog-update.sh` — catalog update helper used in an earlier session.

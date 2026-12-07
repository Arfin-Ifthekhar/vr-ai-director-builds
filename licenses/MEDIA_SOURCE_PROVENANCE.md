# Native media source provenance

This file describes the source accompanying the selected OBS Studio 33.0.1 Windows x64 runtime. The authoritative machine-readable inventory is [`MEDIA_SOURCE_MANIFEST.json`](MEDIA_SOURCE_MANIFEST.json). `scripts/fetch-media-runtime.sh --with-sources` verifies each archive's pinned SHA-256 before assembling ignored `runtime/corresponding-source`; the release builder packages that directory as `SourceDependencies.zip` beside the Windows installer. The bundle contains 21 source archives, `SHA256SUMS`, this manifest, OBS's `COPYING`, and 98 license files supplied by `obs-deps`. It is about 263.8 MiB before zipping.

## Why these revisions

The binary runtime comes from the official [OBS Studio 33.0.1 Windows x64 release](https://github.com/obsproject/obs-studio/releases/tag/33.0.1). Its matching `OBS-Studio-33.0.1-Sources.tar.gz` is the first archive. That source's `CMakePresets.json` pins the Windows x64 prebuilt `obs-deps` version `2026-10-23` and SHA-256 `7508972a867a0ef68c26cd8bdba61fd999edd0a92fa9eb9585774de9bf51bfbe`. The second archive is the source at that `obs-deps` tag; it includes its Windows build recipes, patches, and license copies. The other 19 source archives use the exact revisions declared by those recipes for the media dependencies selected in our runtime: Intel oneVPL, AMD AMF, FFmpeg, curl, zlib, x264, opus, ogg, vorbis, libvpx, SVT-AV1, aom, libtheora, LAME, mbedTLS, SRT, librist, RNNoise, and SpeexDSP. The librist archive also contains its vendored cJSON, LZ4, and mbedTLS source; the OBS source archive contains its `w32-pthreads` implementation and the selected OBS modules. RNNoise and SpeexDSP are statically linked into the selected `obs-filters` module. The fetcher checks each dependency revision against its pinned `obs-deps` recipe or release checksum.

The selected OBS binaries are `obs.dll`, `libobs-d3d11.dll`, `libobs-winrt.dll`, `w32-pthreads.dll`, the FFmpeg and media dependency DLLs, eight OBS modules, and four OBS helper executables. Intel QSV uses the `obs-qsv11` module and `obs-qsv-test.exe`. AMD AMF uses the already selected `obs-ffmpeg` module and `obs-amf-test.exe`. The helpers must be copied beside the application executable because OBS locates them through its executable path. Their direct imports need no additional bundled DLLs beyond this runtime and the separately installed VC++ prerequisite. Intel and AMD GPU driver components are supplied by the user's Windows system and are not redistributed. `scripts/audit-media-runtime.py` checks all declared P/Invoke symbols against the selected `obs.dll` exports and all selected x64 PE files' direct non-system imports. The bundle omits OBS Studio's Qt application, browser, virtual camera, and unrelated modules; their dependency sources are outside this selected runtime's scope.

## Reproduction and limits

From the project root, run:

```sh
scripts/fetch-media-runtime.sh --with-sources
scripts/audit-media-runtime.py
cd runtime/corresponding-source && shasum -a 256 -c SHA256SUMS
```

`--archive` and `--source-cache` accept local copies while retaining hash verification. Do not replace these archives with links alone in a distributed release. Keep the OBS GPL text at `media-runtime/data/obs-studio/license/gplv2.txt` and ship the companion source bundle with the installer. Upstream license texts are in each source archive; the `obs-deps` copies are also extracted for convenient inspection.

This is a reproducible source inventory tied to the release's published dependency preset and recipes. It is not a signed software bill of materials or byte-for-byte attestation of how OBS's prebuilt archive was compiled. The pinned recipes may depend on ordinary build tools and system SDKs that are not in this source bundle. This source package does not claim to settle all upstream license, codec patent, or wider redistribution questions. If a different OBS release or a different binary selection is packaged, regenerate the runtime, manifest, and companion source bundle from that release's corresponding build inputs before distributing it.

The Microsoft Visual C++ x64 Redistributable is a separate setup-time download. It and its DLLs are absent from the app and source bundle; `packaging/Install-MediaRuntime.ps1` pins and verifies the download's hash and Windows Authenticode signature before installing it.

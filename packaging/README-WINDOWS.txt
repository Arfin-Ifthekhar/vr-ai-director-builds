VR AI Director — Windows diagnostic build

INSTALL
Run the VR AI Director setup executable. The installer includes
the app, the embedded media runtime and Microsoft’s official Visual C++
prerequisite. Setup installs the Microsoft runtime only if the PC needs it,
after checking its hash and Windows signature, so no internet is needed.
Your headset’s PC app (Meta Quest Link, SteamVR or Virtual Desktop) is
installed separately from its maker.
No separate OBS or .NET installation is required. Launch VR AI Director from
the Start menu after setup. This release targets Windows 11 x64 with a GPU that provides NVIDIA NVENC,
AMD AMF or Intel Quick Sync H.264 hardware encoding. The app automatically
initializes an available hardware encoder. GPU model and driver support
matter; vendor name alone is not enough. No software encoder is selected
as a silent fallback. Windows 10 x64 compatibility needs separate testing.

PORTABLE PACKAGE
Extract the entire ZIP. Keep all files beside VRAIDirector.exe and retain
media-runtime/. If Health reports a missing Microsoft runtime, install
the official Microsoft Visual C++ x64 runtime from
https://aka.ms/vs/17/release/vc_redist.x64.exe, then restart.

FIRST USE
System health → Copy diagnostics copies the adapter list, native startup trace
and initialization results. The trace is also saved in
%LOCALAPPDATA%\VR AI Detector\logs\libobs-startup.txt.
D3D11 startup and YouTube ingest on the Intel/NVIDIA laptop are unverified.

The shared library shows the compatibility status for each game. Select
a Supported game for playback. Unverified entries require developer testing.

For an integrated game: select it in Game library, prepare/export it to a
new folder, launch it, and select its program window. Choose microphone
and game audio in Audio. Enter your YouTube RTMPS stream key in Broadcast;
Windows protects the saved key for your Windows user account.

APP UPDATES
Settings > General > Check for updates checks the published release version.
A newer release with a published installer link offers Download update in
your browser. Setup is run manually; the app does not execute downloaded
installers automatically. Offline checks show an error, not "up to date".

Creator access is in Settings. Only the creator can add game manifests.
Creator credentials are delivered separately, never inside this package.

VALIDATION BOUNDARY
This package was cross-built on macOS and structurally audited. Windows
GPU capture, headset behavior, YouTube ingest, and glass-to-glass local
latency still require the Windows acceptance checklist in docs/.
The target is native 1280x720 at 30 FPS, with local director latency <=500ms.
It is not yet a measured performance guarantee; YouTube audience delay
is allowed. No fabricated performance readings are shown.

The app is not code-signed. Windows may show a publisher warning. Verify
the provided SHA256SUMS before installation; a public distribution release
should be signed with the creator's code-signing certificate.

Uninstall retains preferences, recordings and prepared games stored in
your user folders. Source and third-party license notices accompany the
release. This testing build is licensed under GPL-2.0-or-later.

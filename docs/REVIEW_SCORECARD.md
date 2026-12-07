# Independent release review

Scores reflect code review and the tests that were actually run. They do not certify unexecuted Windows/GPU behavior. The user requested an approval threshold **above 8/10**; a blocking defect prevents approval regardless of an average.

| Component | First review | Current | Evidence / remaining gate |
|---|---:|---:|---|
| Native desktop UI and interaction | 6.5 | 8.8 source + visual review | Reviewed real native renders against the approved concept; matched shell, sidebar, Studio columns, dock, light glass and red accents. Fixed preview recreation, 40% transparency, close/flush, real presets, microphone filters and session deletion. 13 UI tests pass. All 39 concept states are mapped in UI_PARITY.md; Windows rendering remains an acceptance check. |
| Embedded media | 6.5 | 8.6 source review | dB meters, aspect fit, native encoder ID selection, stop lifetime, callback draining repaired; 18 tests; 92 native exports and 25 x64 PE dependency checks. Real microphone processing included. Windows capture/encode/stream tests pending. |
| Game preparation and director | 6.0 | 8.5 source review | Replaced unsupported URP Camera.Render path, phase-locked cadence, bounded authenticated IPC and reconnect. 35 tests passed; final URL/path/size alignment, aspect-fit presentation and stale-frame suppression reviewed. Actual Windows game validation pending. |
| Shared services and Cloudflare backend | 7.0 | 8.7 source + live API review | 35 service tests and 11 real Miniflare D1 tests; null/corrupt/future cache and request/schema/auth fixes. Real Cloudflare HTTPS health/catalog/login/logout/revocation/unauthorized checks passed; actual .NET catalog client connected. |
| Installer/package | 6.5 | 8.7 structural review | Self-contained x64 cross-publish, owned-file uninstall, verified prerequisite download and source companions reviewed. Dependency, hash and credential-exclusion audits passed. Each delivered assembly runs those audits again; its results are recorded in RELEASE-VERIFICATION.json. Windows installer execution remains pending. |
| Actual 720p30 / max500ms acceptance | — | Unscored | Requires supplied Windows Karting build, real Windows GPU/headset and presentation-time measurement. |

Weights: correctness/completeness 30%; reliability/resource lifetime 20%; performance/truthful instrumentation 20%; security/integrity 15%; UX/maintainability 15%.

Known scope decisions: user will provide a Windows game build; no temporary Unity install. No fabricated game entries or compatibility claims. The deliverable is a Windows testing build with functioning services, not a hardware-certified public production release.

## Final review outcome

All five implementation components exceed the requested 8/10 approval threshold for a Windows testing package. Final desktop test totals are 101 (13 App, 35 Services, 18 Media, 35 GameIntegration), plus 11 backend integration tests: **112 passed**. Live Cloudflare checks also passed. Scores are engineering review judgments, not measured percentages of visual or runtime correctness.

The native UI was compared visually at the reference dimensions. A precise 95% pixel-similarity result is **not** claimed: real empty states, game names, measurements and supported controls differ from simulated concept content. Main layout, spacing, icon family, colors and surface opacity follow the reference. Final appearance on Windows and the user's acceptance of fidelity remain open.

The 720p30 and maximum 500 ms target is unscored until the Windows acceptance protocol is run. No playable game is bundled; the user will supply the first Windows Karting build.

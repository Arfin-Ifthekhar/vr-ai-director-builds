# Automatic game builds from GitHub

**Intent.** A developer pastes a link to an open-source Unity VR game. The game is built for Windows with VR AI Director built in and appears in the game library as Unverified. After a headset test the developer marks it Supported.

**Summary.** The pieces are a Unity package (a port of the director plugin, plus an editor builder), a GitHub Actions workflow in a separate public builds repository (GameCI, Linux runner building Windows Mono), catalog routes with a builds table, and app support for `integration: "built-in"` games and developer test installs. See `docs/AUTOMATIC_BUILDS.md`.

## Layers touched
- Unity package: `build-service/unity-package/com.vraidirector.director` (new).
- Workflow and scripts: `build-service/` (new; pushed to the builds repository).
- Backend: `src/builds.ts` (new), `src/index.ts` (routes), `src/manifest.ts` (integration field), `migrations/0002_builds.sql`, `wrangler.jsonc` (BUILDS_REPO var), `scripts/setup-build-service.mjs` (new), tests `builds.test.ts`.
- Core and app: `Contracts.cs` (Integration, AllowUnverifiedForTesting, GameBuild, ICatalogService build methods with defaults), `ManifestValidator.cs`, `GamePreparationService.cs`, `CatalogService.cs`, `UiReadiness.cs`, `MainWindow.Builds.cs` (new), Settings / Dialogs / Library / StudioLibrary edits. Tests: `CatalogBuildTests.cs`, preparation tests, UI test.
- Not touched: `plugins/UnityDirector` (it must stay byte-identical to the shipped plugin ZIP).

## Risks and coupling
- The director runtime is duplicated from the plugin. Protocol changes must be made in both.
- Building untrusted projects runs their editor code with the Unity login available. Use a dedicated Unity account. The publishing token is kept out of that job.
- The catalog trusts manifests signed with the builder token. It enforces the release URL prefix, the Unverified state and no packages.

## Removal procedure
1. Delete the builds repository on GitHub, the Cloudflare secrets `GITHUB_DISPATCH_TOKEN` and `BUILDER_TOKEN_HASH`, and the `BUILDS_REPO` var.
2. Delete `build-service/`, `backend/src/builds.ts`, `backend/scripts/setup-build-service.mjs`, `backend/tests/builds.test.ts`, `src/VRAIDetector.App/MainWindow.Builds.cs`, `tests/VRAIDetector.Services.Tests/CatalogBuildTests.cs` and `docs/AUTOMATIC_BUILDS.md`.
3. Remove the routes from `index.ts` and the `integration` handling from `manifest.ts`, `Contracts.cs`, `ManifestValidator.cs` and `GamePreparationService.cs`. Built-in games already in the catalog would then fail validation, so delete those catalog rows first.
4. The `builds` table can stay. It is unused once the routes are gone.

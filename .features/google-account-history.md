# Sign in with Google and saved session history (2026-11-19)

**Intent.** Players sign in with Google so their session history follows them to any PC.

**Summary.** OAuth for installed apps (system browser, 127.0.0.1 loopback listener, PKCE S256, state). The app sends the code and verifier to the Worker, which exchanges them with Google using a Worker secret and checks the ID token's aud/azp/iss/exp. The Worker issues its own 90-day token (stored hashed). History is the existing Sessions list, synced both ways.

## Layers
- Backend: `src/accounts.ts` (new), `src/index.ts` (route, /privacy, AccountError, cleanup cron), `migrations/0003_accounts.sql` (users, user_sessions, session_history), `tests/accounts.test.ts`, `scripts/e2e-account-server.mjs`.
- Core: `IAccountService`, `PlayerAccount`, `AppServices.Account`, `SessionRecord.Device`, `ISettingsStore` account token methods.
- Services: `AccountService.cs` (new), `LocalSettingsStore` (DPAPI `account-token.protected`), `AppBootstrap` (registers it), csproj InternalsVisibleTo.
- App: `MainWindow.Account.cs` (new); avatar initial, Account dialog card, Settings → Account tab, Sessions sync strip and device names, sync after session saves, deleting a session also deletes it from the account.
- Tests: `AccountServiceTests` (8), `AccountEndToEndTests` (runs via `scripts/e2e-account.sh`), backend `accounts.test.ts` (14).
- Docs: `docs/GOOGLE_SIGN_IN.md`.

## Risks
- Needs GOOGLE_CLIENT_ID (var) and GOOGLE_CLIENT_SECRET (secret) on the Worker, and migration 0003 applied remotely. Until then the app says sign-in isn't available.
- History endpoints have batch and size limits but no per-user rate limit.

## Removal
1. Restore `src`, `tests`, `backend/src` from `.features/originals-2026-11-19/before-account-headset-progress.tgz` for the files listed above (diff first, other features changed some of the same files).
2. Delete the new files listed above. Keep migration 0003's tables or drop them with a new migration.
3. Run all test suites and `scripts/build-release.sh`.

## What removal will not undo
Accounts and history already stored in D1; `account-token.protected` and `account.json` on players' PCs.

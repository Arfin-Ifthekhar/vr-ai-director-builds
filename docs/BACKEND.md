# Shared library and creator access

The Cloudflare Worker serves catalog metadata from D1. Game downloads and integration assets use approved public HTTPS URLs; capture, GPU encoding, game modification and YouTube streaming remain on Windows. No cloud GPU or game process is involved. The Worker does not proxy arbitrary URLs.

## Routes
- `GET /v1/catalog`: public game manifests; empty until real games are added.
- `POST /v1/creator/login`: username and generated secret password → opaque two-hour session.
- `POST /v1/creator/games`: add-only, authenticated, schema validated, duplicate ID rejected.
- `POST /v1/creator/logout`: revoke the session on the server.
- `GET /health`: service identity, no secrets or account details.

There are no public account-creation, password-reset, role-change, edit-game, delete-game, shell execution or general admin routes.

## Authentication
The developer chooses their own username and password with `npm run set-developer-login` (in `backend`, Node 22.12+). The script asks for both in the terminal and hides the password. It hashes the password locally with **PBKDF2-SHA256, 100,000 iterations** (the Workers maximum) and a random 16-byte salt, then applies an HMAC with the server-only pepper. It then deploys the Worker, uploads only `CREATOR_USERNAME` and `CREATOR_PASSWORD_HASH` (`pbkdf2-sha256$<iterations>$<salt>$<hex>`) as Cloudflare secrets, and deletes every existing developer session. The plaintext password is never written to disk or sent anywhere. Passwords must be at least 12 characters, must not contain the username, and must not be trivially guessable. The Worker still accepts the older 64-hex HMAC verifier from the original machine-generated credential, so it keeps working until the script replaces it.

Session tokens are 256-bit random values; D1 stores only SHA-256 token hashes and expiry. Sessions are revoked by logout and expire after two hours. Login attempts are limited to five per IP and 100 across all IPs per fixed 15-minute window, with bucket identifiers HMAC-hashed before storage. Cloudflare provides the trusted client IP header. Daily cleanup removes expired sessions and attempts. To change the password, run the script again. The app holds developer sessions in memory only.

## Deploy
1. `npm ci` in `backend`; `npm test`.
2. `npx wrangler login --use-keyring` (interactive Cloudflare approval).
3. `npx wrangler d1 create vr-ai-detector-catalog`; put its returned UUID in `wrangler.jsonc`.
4. `npx wrangler d1 migrations apply vr-ai-detector-catalog --remote`.
5. `node scripts/provision-creator.mjs` once (creates the pepper); keep `.private` excluded from archives/source distribution. Then `npm run set-developer-login` to choose your own login.
6. `npx wrangler deploy`; `npx wrangler secret bulk ../.private/cloudflare-secrets.json`.
7. Verify `/health`, empty `/v1/catalog`, failed anonymous creation and successful creator login/logout, then bake the HTTPS base URL into the release's public `appsettings.json`.

Use the existing account's free Workers/D1 plan initially. Free quotas are not a guarantee for an unlimited public service; monitor usage in Cloudflare. Large game archives need suitable asset hosting and rights to distribute. R2 can host assets if enabled separately; this implementation does not silently enable paid billing.

## Validation and boundaries
The Worker limits requests to 32 KiB, catalogs to 1,000 entries, validates hashes and safe Windows paths, and rejects private/literal-local or non-HTTPS asset URLs. Preparation revalidates downloads and archive contents on the client. HTTPS and checksums protect transport/integrity; the creator account is the trust root for approving executable integration packages. Windows game compatibility remains an actual per-game acceptance test, not something a catalog flag can prove.

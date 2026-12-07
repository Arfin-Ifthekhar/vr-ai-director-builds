# Turning on "Sign in with Google"

The app and the server are ready. Sign-in stays switched off ("Google sign-in isn't available right now") until the server has a Google OAuth client. You do these steps yourself, because they create credentials in your Google account.

## 1. Create the OAuth client (Google Cloud console)
1. Open console.cloud.google.com and create a project, for example `vr-ai-director`.
2. **APIs & Services → OAuth consent screen**:
   - User type **External**, app name **VR AI Director**, your support email.
   - Scopes: only `openid`, `email` and `profile`. These aren't sensitive scopes, so Google doesn't need to review the app.
   - Privacy policy link: `https://download.vr-ai-director.workers.dev/privacy`
   - While it's in **Testing**, only the test users you list can sign in. Choose **Publish app** when anyone should be able to.
3. **APIs & Services → Credentials → Create credentials → OAuth client ID**, type **Desktop app**. Keep the client ID and client secret.

## 2. Give them to the server
In `backend/`:
```
npx wrangler d1 migrations apply vr-ai-detector-catalog --remote
npx wrangler secret put GOOGLE_CLIENT_SECRET
```
Type the secret into the hidden prompt. Then add the client ID, which is public, to `vars` in `backend/wrangler.jsonc`:
```
"GOOGLE_CLIENT_ID": "1234567890-xxxx.apps.googleusercontent.com"
```
and deploy with `npx wrangler deploy`.

## How it works
- The app opens Google's page in the player's browser. Google sends a one-time code back to the app on `127.0.0.1` (OAuth for installed apps, with PKCE).
- The app hands the code to the server, which exchanges it with Google using the secret. The secret never ships in the app.
- The server stores the Google account ID, email and name, plus the player's session history (game, times, status, PC name). Recordings and stream keys stay on the PC.
- Players can delete their account and history under **Account → Delete account…**. The privacy page explains all of this.

## Testing without Google
`scripts/e2e-account.sh` runs the real Worker locally with a simulated Google and two simulated PCs.

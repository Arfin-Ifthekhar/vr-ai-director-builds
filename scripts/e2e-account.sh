#!/usr/bin/env bash
# End-to-end account test: the real Worker on a local D1 database (Google simulated), and the desktop app's
# AccountService on two simulated PCs. Needs Node 22 and the .NET SDK in .tools/dotnet.
set -euo pipefail
cd "$(dirname "$0")/.."
PORT="${1:-8799}"
(cd backend && npm run --silent bundle >/dev/null)
LOG="$(mktemp)"
# Keeping stdin open keeps the server running until this script ends.
# The server runs until this script ends (it reads stdin; tail never closes it), not for a fixed 10 minutes.
(cd backend && tail -f /dev/null | node scripts/e2e-account-server.mjs "$PORT" >"$LOG" 2>&1) &
SERVER=$!
trap 'pkill -P "$SERVER" 2>/dev/null || true; kill "$SERVER" 2>/dev/null || true; rm -f "$LOG"' EXIT
for _ in $(seq 1 120); do grep -q '^E2E_SERVER ' "$LOG" && break; sleep 0.5; done
LINE="$(grep '^E2E_SERVER ' "$LOG" || true)"
[ -n "$LINE" ] || { echo "The local Worker didn't start:"; cat "$LOG"; exit 1; }
URL="${LINE#E2E_SERVER }"
echo "Local Worker: $URL"
VRAID_E2E_SERVER="$URL" .tools/dotnet/dotnet test tests/VRAIDetector.Services.Tests --filter AccountEndToEndTests

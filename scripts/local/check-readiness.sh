#!/usr/bin/env bash
# Kiểm tra health/live, health/ready, Google config (không in secret).
set -euo pipefail
BASE="${API_BASE:-http://localhost:5080}"
echo "=== /api/health/live ==="
curl -fsS "$BASE/api/health/live"; echo
echo "=== /api/health/ready ==="
curl -fsS "$BASE/api/health/ready"; echo
echo "=== /api/auth/google/config ==="
curl -fsS "$BASE/api/auth/google/config"; echo
echo "=== Redirect /api/auth/google/start (Location, không follow) ==="
curl -sS -o /dev/null -D - "$BASE/api/auth/google/start?audience=site" \
  | grep -iE '^(HTTP/|location:|set-cookie:)' \
  | sed -E 's/(client_id=)[^&]+/\1<redacted>/I'

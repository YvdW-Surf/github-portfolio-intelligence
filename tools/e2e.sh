#!/bin/sh
# Builds the application, runs the end-to-end tests in a separate stack and removes that stack again.
# Set KEEP=1 to leave it running at http://localhost:5081.
cd "$(dirname "$0")/.." || exit 1
export DATABASE_PASSWORD=e2e
stack="docker compose -f compose.yaml -f compose.e2e.yaml"
$stack down --volumes >/dev/null 2>&1
$stack up --build --wait || { $stack logs app; $stack down --volumes; exit 1; }
(cd web && npm run e2e); result=$?
[ "$KEEP" = 1 ] || $stack down --volumes
exit $result

#!/usr/bin/env bash
# Seeds a ValuePulse install with the sample data products in seed/products (BIRD sample databases).
# Idempotent: run it again at any time; what is already there is left unchanged.
#
#   VP_URL=http://localhost:5276 VP_TOKEN_FILE=/path/to/bootstrap-token \
#   VP_SAMPLES_PG_HOST=… VP_SAMPLES_PG_USER=… VP_SAMPLES_PG_PASSWORD=… \
#   VP_SAMPLES_MYSQL_HOST=… VP_SAMPLES_MYSQL_USER=… VP_SAMPLES_MYSQL_PASSWORD=… \
#   seed/seed.sh [--plan] [--only formula-1.json] [--map mapping.json]
#
# Sign-in (first match): VP_TOKEN, VP_TOKEN_FILE, or VP_CLIENT_ID + VP_CLIENT_SECRET (an integration).
# See seed/README.md for every setting.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PY="${PYTHON:-python3}"
command -v "$PY" >/dev/null || { echo "seed: python3 is required" >&2; exit 2; }
exec "$PY" "$HERE/tools/seed.py" "$@"

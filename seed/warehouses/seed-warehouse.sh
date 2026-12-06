#!/usr/bin/env bash
# Optional: load BIRD samples (default Thrombosis + Formula 1) into Snowflake, BigQuery or Databricks, create the
# ValuePulse connection, and seed the matching data products there.
#
#   seed/warehouses/seed-warehouse.sh snowflake|bigquery|databricks [--products thrombosis-prediction,formula-1]
#                                     [--check] [--dry-run] [--skip-load] [--skip-seed] [--teardown]
#
# Writes Apache Iceberg tables into the warehouse you point it at (schema / dataset valuepulse_samples). Run --check
# first: it only reads, and lists the privileges and settings that are missing. --dry-run prints every SQL / CLI call
# and contacts nothing; --teardown removes it all again. See seed/README.md and
# guide/data-products/iceberg-warehouse-permissions.md.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PY="${PYTHON:-python3}"
VENV="$HERE/.venv"
if ! "$PY" -c "import sqlglot" 2>/dev/null; then
  if [ ! -x "$VENV/bin/python" ]; then
    echo "seed-warehouse: installing sqlglot into $VENV" >&2
    "$PY" -m venv "$VENV"
    "$VENV/bin/pip" install --quiet "sqlglot>=30,<31"
  fi
  PY="$VENV/bin/python"
fi
case "${1:-}" in
  snowflake) command -v snow >/dev/null || [[ " $* " == *" --dry-run "* || " $* " == *" --skip-load "* || " $* " == *" --check "* ]] || { echo "seed-warehouse: the Snowflake CLI (snow) is needed to load" >&2; exit 2; } ;;
  bigquery)  command -v bq   >/dev/null || [[ " $* " == *" --dry-run "* || " $* " == *" --skip-load "* || " $* " == *" --check "* ]] || { echo "seed-warehouse: the bq CLI (Google Cloud SDK) is needed to load" >&2; exit 2; } ;;
  databricks) ;;
  *) echo "usage: $0 snowflake|bigquery|databricks [--products …] [--check] [--dry-run] [--skip-load] [--skip-seed] [--teardown]" >&2; exit 2 ;;
esac
exec "$PY" "$HERE/warehouse.py" "$@"

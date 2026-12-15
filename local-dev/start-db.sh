#!/usr/bin/env bash
# Starts (or stops with: ./start-db.sh stop) the local Postgres on port 5433. user/password: postgres/postgres
# Embedded binaries cover macOS on Apple Silicon and Intel. On Linux or Windows, run Postgres 17 on port 5433 yourself.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
case "$(uname -s)-$(uname -m)" in
  Darwin-arm64) PLAT=darwin-arm64 ;;
  Darwin-x86_64) PLAT=darwin-x64 ;;
  *)
    echo "start-db.sh includes Postgres for macOS (Apple Silicon and Intel) only." >&2
    echo "On this machine, run Postgres 17 on port 5433 (user and password: postgres)." >&2
    exit 1
    ;;
esac
B="$HERE/node_modules/@embedded-postgres/$PLAT/native/bin"
if [ ! -x "$B/pg_ctl" ]; then
  echo "Embedded Postgres for $PLAT is not installed." >&2
  echo "From local-dev, run: npm install" >&2
  exit 1
fi
if [ "${1:-}" = "stop" ]; then
  "$B/pg_ctl" -D "$HERE/pgdata" stop
else
  "$B/pg_ctl" -D "$HERE/pgdata" -l "$HERE/pg.log" -o "-p 5433" start
fi

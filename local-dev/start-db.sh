#!/usr/bin/env bash
# Starts (or stops with: ./start-db.sh stop) the local Postgres on port 5433. user/password: postgres/postgres
HERE="$(cd "$(dirname "$0")" && pwd)"
B="$HERE/node_modules/@embedded-postgres/darwin-arm64/native/bin"
if [ "$1" = "stop" ]; then "$B/pg_ctl" -D "$HERE/pgdata" stop; else "$B/pg_ctl" -D "$HERE/pgdata" -l "$HERE/pg.log" -o "-p 5433" start; fi

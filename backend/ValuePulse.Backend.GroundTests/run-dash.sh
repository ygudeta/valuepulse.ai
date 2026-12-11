#!/bin/bash
# usage: run-dash.sh <outfile> [prompt]
S="$(cd "$(dirname "$0")" && pwd)"
cd ../../local-dev
set -a; eval "$(grep '^export' run-backend.sh | sed 's/^export //')"; . ./.env.anthropic 2>/dev/null; set +a
export PATH="$HOME/.dotnet:$PATH"
cd "$S"
DASH_OUT="$1" DASH_PROMPT="$2" dotnet test --filter "FullyQualifiedName~DashboardLive" --logger "console;verbosity=normal" > "$1.log" 2>&1
grep -E "error CS|Passed!|Failed!|Exception" "$1.log" | head -20

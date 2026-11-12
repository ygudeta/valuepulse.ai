#!/bin/bash
S="$(cd "$(dirname "$0")" && pwd)"
cd ../../local-dev
set -a; eval "$(grep '^export' run-backend.sh | sed 's/^export //')"; . ./.env.anthropic 2>/dev/null; set +a
export PATH="$HOME/.dotnet:$PATH" DOTNET_ROOT=$HOME/.dotnet
cd "$S"
SAVED_OUT="$1" SAVED_ONLY="$2" SAVED_REPLACE="$3" dotnet test --no-build --filter "FullyQualifiedName~SavedFlowsLive" --logger "console;verbosity=normal" > "$1.log" 2>&1
grep -E "Passed!|Failed!|Exception" "$1.log" | head -20

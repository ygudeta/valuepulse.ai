#!/bin/bash
# usage: run-live.sh "<question>" <outfile>
S="$(cd "$(dirname "$0")" && pwd)"
cd ../../local-dev
set -a; eval "$(grep '^export' run-backend.sh | sed 's/^export //')"; . ./.env.anthropic 2>/dev/null; set +a
export PATH="$HOME/.dotnet:$PATH"
cd "$S"
INVESTIGATE_Q="$1" INVESTIGATE_OUT="$2" dotnet test --filter "FullyQualifiedName~InvestigationLive" 2>&1 | grep -E "error CS|Passed!|Failed!|Exception|   at " | head -20

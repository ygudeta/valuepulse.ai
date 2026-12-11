#!/bin/bash
S="$(cd "$(dirname "$0")" && pwd)"
cd ../../local-dev
set -a; eval "$(grep '^export' run-backend.sh | sed 's/^export //')"; . ./.env.anthropic 2>/dev/null; set +a
export PATH="$HOME/.dotnet:$PATH"
cd "$S"
ACCESS_OUT="$1" dotnet test --filter "FullyQualifiedName~AccessLive" 2>&1 | grep -E "error CS|Passed!|Failed!" | head -10

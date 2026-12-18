#!/bin/bash
# Runs RequestAuditLive against the local dev database. Usage: run-request-audit.sh <output file>
S="$(cd "$(dirname "$0")" && pwd)"
LD="$HOME/Documents/valuepulse/local-dev"
set -a; eval "$(grep '^export ConnectionStrings__' "$LD/run-backend.sh" | sed 's/^export //')"; set +a
export PATH="$HOME/.dotnet:$PATH"
cd "$S"
REQUEST_AUDIT_OUT="$1" ASPNETCORE_ENVIRONMENT=Development dotnet test --filter "FullyQualifiedName~RequestAuditLive" 2>&1 | grep -E "error CS|Passed!|Failed!|Failed " | head -10

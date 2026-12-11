#!/usr/bin/env bash
# Copies the working folders into this repo, leaving out build output, local data and secrets.
# Usage: scripts/import-workspace.sh [workspace] [tests]
#   workspace: folder holding ValuePulse.Backend-master, web-spa-client-prod and local-dev (default ~/Documents/valuepulse)
#   tests:     optional folder holding the GroundTests project
# Secrets in the working copy (appsettings.json, hardcoded test-console connection strings, ...) are replaced with
# placeholders here; real values belong in environment variables or `dotnet user-secrets`, never in git.
set -euo pipefail
REPO="$(cd "$(dirname "$0")/.." && pwd)"
WS="${1:-$HOME/Documents/valuepulse}"
TESTS="${2:-}"

# never published: a colleague's old notes, a scratch console with hardcoded credentials, a stray server copy
COMMON=(--exclude 'Abel Code/' --exclude ValuePulse.Backend.TestConsole/ --exclude 'valuepulse@*' --exclude .DS_Store --exclude '*.log' --exclude .idea/ --exclude .vs/ --exclude '*.user')

rsync -a --delete "${COMMON[@]}" \
  --exclude bin/ --exclude obj/ --exclude .venv/ --exclude __pycache__/ --exclude TestResults/ \
  --exclude '*.pem' --exclude '*.p8' --exclude '*.pfx' --exclude Snowflake.Key/ \
  --exclude ValuePulse.Backend.GroundTests/ --exclude App_Data/ \
  "$WS/ValuePulse.Backend-master/" "$REPO/backend/"

rsync -a --delete "${COMMON[@]}" \
  --exclude node_modules/ --exclude dist/ --exclude coverage/ --exclude test-results/ --exclude playwright-report/ \
  --exclude .env.local --exclude tests/harness/ --exclude public/workiq/ \
  "$WS/web-spa-client-prod/" "$REPO/frontend/"

# WorkIQ desktop sync client (Computers): source only
if [ -d "$WS/workiq-desktop" ]; then
  rsync -a --delete "${COMMON[@]}" --exclude bin/ --exclude obj/ --exclude publish/ "$WS/workiq-desktop/" "$REPO/workiq-desktop/"
fi

mkdir -p "$REPO/local-dev"
for f in run-backend.sh dev-env.sh start-db.sh package.json package-lock.json scopes.json; do
  [ -f "$WS/local-dev/$f" ] && cp "$WS/local-dev/$f" "$REPO/local-dev/$f"
done
# project skills (how PulseIQ / Work should build things, e.g. data-rich-work)
if [ -d "$WS/.claude/skills" ]; then
  mkdir -p "$REPO/.claude/skills"
  rsync -a --delete "${COMMON[@]}" "$WS/.claude/skills/" "$REPO/.claude/skills/"
fi

# patches to vendored editors (their built bundles under public/workiq/ stay out of git; these record our changes)
if [ -d "$WS/local-dev/patches" ]; then
  mkdir -p "$REPO/local-dev/patches"
  rsync -a --delete "${COMMON[@]}" --include '*.patch' --include '*.md' --exclude '*' "$WS/local-dev/patches/" "$REPO/local-dev/patches/"
fi
# two-company isolation suite (no tokens: they stay in ISO_TOKENS outside the repo)
if [ -d "$WS/local-dev/isolation" ]; then
  mkdir -p "$REPO/local-dev/isolation"
  rsync -a --delete "${COMMON[@]}" --include '*.py' --include '*.mjs' --include '*.js' --include '*.json' --include '*.md' --exclude '*' "$WS/local-dev/isolation/" "$REPO/local-dev/isolation/"
fi
# promotion tool (vpctl), its docs, CI example and local test (no credentials: they come from the environment)
if [ -d "$WS/local-dev/promotion" ]; then
  mkdir -p "$REPO/local-dev/promotion"
  rsync -a --delete "${COMMON[@]}" --include '*/' --include '*.py' --include '*.js' --include '*.json' --include '*.md' --include '*.yml' --exclude '*' "$WS/local-dev/promotion/" "$REPO/local-dev/promotion/"
fi
# enterprise search regression (seed documents and test)
if [ -d "$WS/local-dev/search" ]; then
  mkdir -p "$REPO/local-dev/search"
  rsync -a --delete "${COMMON[@]}" --include '*/' --include '*.py' --include '*.md' --include 'eval_set.json' --exclude '*' "$WS/local-dev/search/" "$REPO/local-dev/search/"
fi
# user and DevOps guide (Markdown + Mintlify docs.json)
if [ -d "$WS/guide" ]; then
  mkdir -p "$REPO/guide"
  rsync -a --delete "${COMMON[@]}" --exclude node_modules/ --exclude .mintlify/ "$WS/guide/" "$REPO/guide/"
fi
# Docker setup and cloud deployment kit (generated settings, data snapshots and bundles in deploy/.out, and what
# setup.sh generates: .env, api.env, secrets/, collab/, never leave the workspace)
if [ -d "$WS/deploy" ]; then
  mkdir -p "$REPO/deploy"
  rsync -a --delete "${COMMON[@]}" --exclude '.out' --exclude '.out/**' --exclude '/.env' --exclude '/api.env' \
    --exclude '/secrets/' --exclude '/collab/' "$WS/deploy/" "$REPO/deploy/"
fi
# sample data products for a fresh install (seed/seed.sh, run by setup.sh --with-samples); generated warehouse output
# (seed/warehouses/out, .venv) stays out
if [ -d "$WS/seed" ]; then
  mkdir -p "$REPO/seed"
  rsync -a --delete "${COMMON[@]}" --exclude 'warehouses/out/' --exclude 'warehouses/.venv/' --exclude '__pycache__/' --exclude '*.tmp' \
    "$WS/seed/" "$REPO/seed/"
fi
# one-command setup at the repository root (a wrapper around deploy/setup.sh)
[ -f "$WS/setup.sh" ] && cp "$WS/setup.sh" "$REPO/setup.sh"
# build context of the web image is the repository root: this keeps it to frontend/ and guide/
[ -f "$WS/.dockerignore" ] && cp "$WS/.dockerignore" "$REPO/.dockerignore"
# provider support access test
if [ -d "$WS/local-dev/support" ]; then
  mkdir -p "$REPO/local-dev/support"
  rsync -a --delete "${COMMON[@]}" --include '*.py' --include '*.md' --exclude '*' "$WS/local-dev/support/" "$REPO/local-dev/support/"
fi
# chargeback test
if [ -d "$WS/local-dev/billing" ]; then
  mkdir -p "$REPO/local-dev/billing"
  rsync -a --delete "${COMMON[@]}" --include '*.py' --include '*.md' --exclude '*' "$WS/local-dev/billing/" "$REPO/local-dev/billing/"
fi
# audit trail test
if [ -d "$WS/local-dev/audit" ]; then
  mkdir -p "$REPO/local-dev/audit"
  rsync -a --delete "${COMMON[@]}" --include '*.py' --include '*.md' --exclude '*' "$WS/local-dev/audit/" "$REPO/local-dev/audit/"
fi
# local services (no secrets: credentials stay in local-dev/.env.services)
mkdir -p "$REPO/local-dev/services"
for f in docker-compose.yml sqlglot.Dockerfile arango_bootstrap.py arango-schema.json; do
  [ -f "$WS/local-dev/services/$f" ] && cp "$WS/local-dev/services/$f" "$REPO/local-dev/services/$f"
done

if [ -n "$TESTS" ]; then
  T="$REPO/backend/ValuePulse.Backend.GroundTests"
  rm -rf "$T"; mkdir -p "$T"
  cp "$TESTS"/*.cs "$TESTS"/GroundTests.csproj "$T/"
  cp "$TESTS"/run-*.sh "$T/" 2>/dev/null || true
  # absolute workspace paths -> paths relative to the test project
  sed -i '' -e "s#$WS/ValuePulse.Backend-master/#../#g" -e "s#$WS/local-dev#../../local-dev#g" "$T"/GroundTests.csproj "$T"/run-*.sh 2>/dev/null || true
fi

python3 "$REPO/scripts/drop_unpublished.py" "$REPO"
python3 "$REPO/scripts/scrub_secrets.py" "$REPO"

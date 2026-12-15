#!/usr/bin/env bash
# Runs the ValuePulse API on http://localhost:5276 against the local Postgres (port 5433).
set -e
HERE="$(cd "$(dirname "$0")" && pwd)"
export PATH="$HOME/.dotnet:$HOME/.dotnet/tools:$PATH" DOTNET_ROOT="$HOME/.dotnet"
export ASPNETCORE_ENVIRONMENT=Development
export ConnectionStrings__DefaultConnection="Host=localhost;Port=5433;Database=valuepulse;Username=postgres;Password=postgres"
export ConnectionStrings__HangFireConnection="Host=localhost;Port=5433;Database=valuepulse_jobs;Username=postgres;Password=postgres;Pooling=true;Minimum Pool Size=0;Maximum Pool Size=30"
# After OAuth sign-in, send the browser back to the local Vite app instead of staging.
export Authentication__Bff__DefaultReturnUrl="https://localhost:7771/"
export Authentication__Bff__AllowedReturnUrlHosts__0="localhost"
# First Google sign-in with this email creates a company + Superadmin role + user + backoffice admin.
# (the email is private: local-dev/.env.superadmin, e.g. export VP_SUPERADMIN_EMAIL=you@example.com)
if [ -z "${VP_SUPERADMIN_EMAIL:-}" ] && [ -f "$HERE/.env.superadmin" ]; then . "$HERE/.env.superadmin"; fi
export Authentication__Provisioning__BootstrapSuperadminEmails__0="${VP_SUPERADMIN_EMAIL:-}"
# Claude (Anthropic) API key for all chat AI. Set it in your shell before running this script:
#   export ANTHROPIC_API_KEY=sk-ant-...
# Loaded from local-dev/.env.anthropic (private file, mode 600) when present.
if [ -z "$ANTHROPIC_API_KEY" ] && [ -f "$HERE/.env.anthropic" ]; then . "$HERE/.env.anthropic"; fi
# Local services (ArangoDB, Qdrant, sqlglot, Airflow): see dev-env.sh
[ -f "$HERE/dev-env.sh" ] && . "$HERE/dev-env.sh"
# OpenAI API key, from local-dev/.env.openai (private file, mode 600) when present.
if [ -z "$OPENAI_API_KEY" ] && [ -f "$HERE/.env.openai" ]; then . "$HERE/.env.openai"; fi
# Cursor API key, from local-dev/.env.cursor (private file, mode 600) when present.
if [ -z "$CURSOR_API_KEY" ] && [ -f "$HERE/.env.cursor" ]; then . "$HERE/.env.cursor"; fi
if [ -z "$ANTHROPIC_API_KEY" ]; then echo "warning: ANTHROPIC_API_KEY is not set; AI features will fail." >&2; fi
API="$HERE/../backend/ValuePulse.Backend"
if [ ! -f "$API/ValuePulse.Backend.API.csproj" ]; then
  echo "error: API project not found at $API" >&2
  exit 1
fi
cd "$API"
exec dotnet run --no-build --launch-profile http

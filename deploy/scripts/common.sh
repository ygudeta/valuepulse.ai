#!/usr/bin/env bash
# Shared settings for the deploy scripts. Source it: . "$(dirname "$0")/common.sh"
# Settings come from the environment or, when present, from deploy/.out/cloud.env (this computer only, never committed):
#   DOMAIN        the app's host name, e.g. valuepulse.example.com (or ROOT_DOMAIN: then <cloud>.ROOT_DOMAIN)
#   ADMIN_EMAIL   its first sign-in becomes Superadmin (fresh installs)
#   DATA          fresh (default: empty databases, setup.sh on the VM) | snapshot (copy this computer's local
#                 development data: the maintainers' test environments; needs the development workspace)
#   WITH          optional parts for setup.sh --with (default all: engines,airflow,collab); WITH_SAMPLES=1 loads the samples
#   REPO_URL      repository the VM builds from (default the public GitHub repository, over HTTPS)
#   REPO_REF      commit, branch or tag to deploy (default: this checkout's commit, which must be pushed)
#   REPO_KEY      optional read-only deploy key, only for a private repository over SSH
#   ANTHROPIC_API_KEY, OPENAI_API_KEY, GOOGLE_CLIENT_ID/SECRET, MICROSOFT_CLIENT_ID/SECRET, GITHUB_CLIENT_ID/SECRET
set -euo pipefail
DEPLOY="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
WS="$(dirname "$DEPLOY")"                                   # the checkout (or the development workspace) holding deploy/
OUT="$DEPLOY/.out"                                          # generated per cloud: settings, logs, snapshot data (never committed)
if [ -f "$OUT/cloud.env" ]; then set -a; . "$OUT/cloud.env"; set +a; fi
REPO="${REPO:-$WS}"                                         # the git checkout whose commit is deployed
LD="$WS/local-dev"
DATA="${DATA:-fresh}"
WITH="${WITH:-all}"
WITH_SAMPLES="${WITH_SAMPLES:-0}"
ROOT_DOMAIN="${ROOT_DOMAIN:-}"
SSH_KEY="${SSH_KEY:-$HOME/.ssh/valuepulse_deploy}"
REPO_KEY="${REPO_KEY:-}"
REPO_URL="${REPO_URL:-https://github.com/ygudeta/valuepulse.ai.git}"
VM_USER="${VM_USER:-vpadmin}"
if [ -z "${DOCKER_HOST:-}" ] && [ -S "$HOME/.colima/default/docker.sock" ]; then export DOCKER_HOST="unix://$HOME/.colima/default/docker.sock"; fi
DOCKER="$(command -v docker || echo docker)"
for p in "$HOME/.local/bin" "$HOME/.homebrew/bin" "$HOME/.dotnet" "$HOME/.dotnet/tools"; do case ":$PATH:" in *":$p:"*) ;; *) PATH="$p:$PATH";; esac; done
export PATH

say() { printf '\033[1;34m▸ %s\033[0m\n' "$*"; }
warn() { printf '\033[1;33m! %s\033[0m\n' "$*" >&2; }
die() { printf '\033[1;31m✗ %s\033[0m\n' "$*" >&2; exit 1; }
# the app's host name for a cloud: DOMAIN, or <cloud>.ROOT_DOMAIN
app_domain() {
  if [ -n "${DOMAIN:-}" ]; then echo "$DOMAIN"
  elif [ -n "$ROOT_DOMAIN" ]; then echo "$1.$ROOT_DOMAIN"
  else die "set DOMAIN (the app's host name, e.g. valuepulse.example.com) or ROOT_DOMAIN (then <cloud>.ROOT_DOMAIN)"; fi
}
ensure_ssh_key() { [ -f "$SSH_KEY" ] || { say "Creating SSH key $SSH_KEY"; ssh-keygen -t ed25519 -N "" -C valuepulse-deploy -f "$SSH_KEY" >/dev/null; }; }
ssh_vm() { ssh -i "$SSH_KEY" -o StrictHostKeyChecking=accept-new -o ServerAliveInterval=30 "$VM_USER@$1" "${@:2}"; }
scp_vm() { scp -C -i "$SSH_KEY" -o StrictHostKeyChecking=accept-new -o ServerAliveInterval=30 -o ServerAliveCountMax=10 "${@:2}" "$VM_USER@$1:"; }
my_ip() { curl -fsS https://api.ipify.org; }

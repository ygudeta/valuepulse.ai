#!/usr/bin/env bash
# Shared settings for the deploy scripts. Source it: . "$(dirname "$0")/common.sh"
set -euo pipefail
DEPLOY="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
WS="$(dirname "$DEPLOY")"                                   # the workspace (~/Documents/valuepulse)
REPO="${REPO:-$HOME/Documents/valuepulse.ai-repo}"            # git repository: images are built from its HEAD
LD="$WS/local-dev"
OUT="$DEPLOY/.out"                                          # generated per cloud: .env, secrets, bundle (never committed)
ROOT_DOMAIN="${ROOT_DOMAIN:-valuepulse.ai}"
SSH_KEY="${SSH_KEY:-$HOME/.ssh/valuepulse_deploy}"
REPO_KEY="${REPO_KEY:-$HOME/.ssh/valuepulse_repo_ro}"     # read-only GitHub deploy key: the VM fetches the code with it
REPO_URL="${REPO_URL:-git@github.com:ygudeta/valuepulse.ai.git}"
VM_USER="${VM_USER:-vpadmin}"
export DOCKER_HOST="${DOCKER_HOST:-unix://$HOME/.colima/default/docker.sock}"
DOCKER="$(command -v docker || echo "$HOME/.homebrew/bin/docker")"
for p in "$HOME/.local/bin" "$HOME/.homebrew/bin" "$HOME/.dotnet" "$HOME/.dotnet/tools"; do case ":$PATH:" in *":$p:"*) ;; *) PATH="$p:$PATH";; esac; done
export PATH

say() { printf '\033[1;34m▸ %s\033[0m\n' "$*"; }
warn() { printf '\033[1;33m! %s\033[0m\n' "$*" >&2; }
die() { printf '\033[1;31m✗ %s\033[0m\n' "$*" >&2; exit 1; }
ensure_ssh_key() { [ -f "$SSH_KEY" ] || { say "Creating SSH key $SSH_KEY"; ssh-keygen -t ed25519 -N "" -C valuepulse-deploy -f "$SSH_KEY" >/dev/null; }; }
ssh_vm() { ssh -i "$SSH_KEY" -o StrictHostKeyChecking=accept-new -o ServerAliveInterval=30 "$VM_USER@$1" "${@:2}"; }
scp_vm() { scp -C -i "$SSH_KEY" -o StrictHostKeyChecking=accept-new -o ServerAliveInterval=30 -o ServerAliveCountMax=10 "${@:2}" "$VM_USER@$1:"; }
my_ip() { curl -fsS https://api.ipify.org; }

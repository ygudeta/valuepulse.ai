#!/usr/bin/env bash
# Shared steps for the per-cloud scripts (aws.sh, gcp.sh, azure.sh). The cloud script defines:
#   CLOUD, create (make or reuse the VM), vm_ip (print its public IP), destroy (delete everything), describe (status line)
# Settings: see common.sh (DOMAIN or ROOT_DOMAIN, ADMIN_EMAIL, DATA, WITH, REPO_URL …).
. "$(dirname "${BASH_SOURCE[0]}")/common.sh"
DRY_RUN="${DRY_RUN:-0}"   # 1: print what would be uploaded and run on the VM, change nothing

# the commit (or branch/tag) the VM builds
repo_ref() {
  if [ -n "${REPO_REF:-}" ]; then echo "$REPO_REF"; return; fi
  if git -C "$REPO" rev-parse HEAD >/dev/null 2>&1; then
    local sha; sha="$(git -C "$REPO" rev-parse HEAD)"
    git -C "$REPO" diff --quiet HEAD 2>/dev/null || warn "uncommitted changes in $REPO: the VM builds the last commit"
    git -C "$REPO" branch -r --contains "$sha" 2>/dev/null | grep -q . \
      || warn "commit ${sha:0:7} may not be pushed to $REPO_URL yet (the VM fetches it from there; or set REPO_REF)"
    echo "$sha"
  else
    echo main
  fi
}

# fresh install (default): the VM clones the repository and runs ./setup.sh --domain; nothing but settings is uploaded
ship_fresh() { # ip, extra setup.sh options
  local ip="$1" extra="${2:-}" dir="$OUT/$CLOUD" ref
  ref="$(repo_ref)"
  [ -n "${ADMIN_EMAIL:-}" ] || die "set ADMIN_EMAIL (its first sign-in becomes Superadmin)"
  [ -n "${ANTHROPIC_API_KEY:-}" ] || warn "no ANTHROPIC_API_KEY: chat and AI features won't answer until one is added"
  [ -n "${OPENAI_API_KEY:-}" ] || warn "no OPENAI_API_KEY: search indexing, web search, dictation and transcripts are off"
  mkdir -p "$dir"; chmod 700 "$OUT" "$dir"
  # settings for the VM's setup.sh (mode 600; the VM keeps its generated passwords in /opt/valuepulse/app/deploy/.env)
  ( umask 077; cat > "$dir/install.env" <<ENV
DOMAIN=$(app_domain "$CLOUD")
ADMIN_EMAIL=$ADMIN_EMAIL
PUBLIC_IP=$ip
WITH=$WITH
WITH_SAMPLES=$WITH_SAMPLES
REPO_URL=$REPO_URL
REPO_REF=$ref
WORKIQ_EDITORS_URL=${WORKIQ_EDITORS_URL:-}
ANTHROPIC_API_KEY=${ANTHROPIC_API_KEY:-}
OPENAI_API_KEY=${OPENAI_API_KEY:-}
GOOGLE_CLIENT_ID=${GOOGLE_CLIENT_ID:-}
GOOGLE_CLIENT_SECRET=${GOOGLE_CLIENT_SECRET:-}
MICROSOFT_CLIENT_ID=${MICROSOFT_CLIENT_ID:-}
MICROSOFT_CLIENT_SECRET=${MICROSOFT_CLIENT_SECRET:-}
MICROSOFT_TENANT_ID=${MICROSOFT_TENANT_ID:-}
GITHUB_CLIENT_ID=${GITHUB_CLIENT_ID:-}
GITHUB_CLIENT_SECRET=${GITHUB_CLIENT_SECRET:-}
ENV
  )
  local files=("$dir/install.env" "$DEPLOY/remote/setup.sh") key=""
  case "$REPO_URL" in git@*|ssh://*) [ -n "$REPO_KEY" ] && [ -f "$REPO_KEY" ] && { key="$REPO_KEY"; files+=("$REPO_KEY"); } || warn "REPO_URL is SSH but no REPO_KEY: the VM can't fetch a private repository";; esac
  if [ "$DRY_RUN" = 1 ]; then
    say "[dry run] would upload: ${files[*]##*/}"
    say "[dry run] would run on $ip: sudo bash setup.sh --fresh ${extra}  (repository $REPO_URL @ ${ref:0:12}, domain $(app_domain "$CLOUD"))"
    return 0
  fi
  say "Copy settings to the VM (the VM fetches the code itself: $REPO_URL @ ${ref:0:12})"
  scp_vm "$ip" "${files[@]}"
  ssh_vm "$ip" "mv -f install.env .vp-install.env && chmod 600 .vp-install.env"
  [ -n "$key" ] && ssh_vm "$ip" "mkdir -p .ssh && mv -f $(basename "$key") .ssh/repo_ro && chmod 600 .ssh/repo_ro"
  say "Build and start on the VM (first time ~20-30 min)"
  ssh_vm "$ip" "sudo bash setup.sh --fresh $extra"
}

# snapshot (DATA=snapshot, maintainers): this computer's local development data and settings, built from the workspace
ship_snapshot() { # ip, with-data(0/1), setup args
  local ip="$1"
  [ -d "$WS/ValuePulse.Backend-master" ] || die "DATA=snapshot needs the development workspace (ValuePulse.Backend-master next to deploy/)"
  [ "$DRY_RUN" = 1 ] && { say "[dry run] snapshot flow: make-env, snapshot, bundle, upload, setup.sh --commit … ${3:-}"; return 0; }
  "$DEPLOY/scripts/make-env.sh" "$CLOUD" "$ip"
  if [ "$2" = 1 ]; then { [ -f "$OUT/data/postgres.dump" ] && [ "${REFRESH_DATA:-0}" = 0 ]; } || "$DEPLOY/scripts/snapshot.sh"; fi
  "$DEPLOY/scripts/bundle.sh"
  say "Copy to the VM (settings + extras; the VM fetches the code from the repository)"
  local sha; sha="$(cat "$OUT/commit")"
  git -C "$REPO" show "$sha:deploy/remote/setup.sh" > "$OUT/setup.sh"
  scp_vm "$ip" "$OUT/extras.tar.gz" "$OUT/$CLOUD/.env" "$OUT/$CLOUD/secrets/appsettings.Production.json" "$OUT/setup.sh"
  if [ -n "$REPO_KEY" ] && [ -f "$REPO_KEY" ]; then
    ssh_vm "$ip" "test -f .ssh/repo_ro" || { scp_vm "$ip" "$REPO_KEY"; ssh_vm "$ip" "mv -f $(basename "$REPO_KEY") .ssh/repo_ro && chmod 600 .ssh/repo_ro"; }
  fi
  if [ "$2" = 1 ] || [[ "${3:-}" == *--databases* ]]; then
    "$DEPLOY/scripts/snapshot-extras.sh"
    ssh_vm "$ip" "rm -rf sample-extras; mkdir -p sample-extras && chmod 700 sample-extras"; scp_vm "$ip" "$OUT/sample-extras/"*; ssh_vm "$ip" "mv -f pg-*.dump mysql-*.sql.gz mssql-* oracle-extras.dmp.gz sample-extras/ 2>/dev/null; true"
  fi
  if [ "$2" = 1 ]; then ssh_vm "$ip" "mkdir -p data && chmod 700 data"; scp -C -o ServerAliveInterval=30 -o ServerAliveCountMax=10 -i "$SSH_KEY" "$OUT/data/"* "$VM_USER@$ip:data/"; fi
  say "Build and start on the VM (first time ~15–25 min)"
  ssh_vm "$ip" "sudo REPO_URL='$REPO_URL' bash setup.sh --commit $sha ${3:-}"
}

summary() {
  local ip="$1" d; d="$(app_domain "$CLOUD")"
  [ "$DRY_RUN" = 1 ] && return 0
  say "Checking https://$d"
  for i in $(seq 1 30); do curl -fsS "https://$d/api/health" >/dev/null 2>&1 && break; sleep 10; done
  curl -fsS "https://$d/api/health" >/dev/null 2>&1 && echo "  ✓ https://$d is up" || warn "https://$d not answering yet (certificate may still be issuing): ./scripts/$CLOUD.sh logs web"
  cat <<MSG

  App            https://$d
  First sign-in  ./scripts/$CLOUD.sh signin-link   (prints the administrator's private link)
  Video          https://meet.$d          Webmail  https://mail.$d
  Trino / Spark  https://trino.$d   https://spark.$d   (user valuepulse; password: ./scripts/$CLOUD.sh ssh, then
                 sudo grep TOOLS_PASSWORD /opt/valuepulse/app/deploy/.env)
  Airflow        https://airflow.$d        (user airflow, AIRFLOW_ADMIN_PASSWORD in the same file)
  CollabIQ mail  firstname.lastname@collabiq.$d
  VM             ssh -i $SSH_KEY $VM_USER@$ip
  Remove it all  ./scripts/$CLOUD.sh down

MSG
}

main() {
  local ip
  case "${1:-}" in
    up)
      app_domain "$CLOUD" >/dev/null
      if [ "$DRY_RUN" = 1 ]; then ip="${DRY_RUN_IP:-203.0.113.10}"; say "[dry run] would create or reuse the VM; using IP $ip"
      else create; ip="$(vm_ip)"; [ -n "$ip" ] || die "no public IP"; say "Public IP $ip"; fi
      "$DEPLOY/scripts/dns.sh" set "$(app_domain "$CLOUD")" "$ip" & local dnspid=$!
      if [ "$DATA" = snapshot ]; then ship_snapshot "$ip" 1; else ship_fresh "$ip" "$([ "$WITH_SAMPLES" = 1 ] && echo --samples)"; fi
      wait "$dnspid" || warn "DNS isn't resolving yet; HTTPS starts working once it does"
      summary "$ip";;
    redeploy) ip="$(vm_ip)"; [ -n "$ip" ] || die "no VM: run up"
      if [ "$DATA" = snapshot ]; then ship_snapshot "$ip" 0; else ship_fresh "$ip"; fi; summary "$ip";;
    databases) ip="$(vm_ip)"; [ -n "$ip" ] || die "no VM: run up"
      if [ "$DATA" = snapshot ]; then ship_snapshot "$ip" 0 --databases; else ship_fresh "$ip" --samples; fi; summary "$ip";;
    fresh-data) [ "$DATA" = snapshot ] || die "fresh-data copies local development data (DATA=snapshot only)"
      ip="$(vm_ip)"; [ -n "$ip" ] || die "no VM: run up"; REFRESH_DATA=1 ship_snapshot "$ip" 1 --fresh-data; summary "$ip";;
    signin-link) ip="$(vm_ip)"; [ -n "$ip" ] || die "no VM"; ssh_vm "$ip" "cd /opt/valuepulse/app && sudo ./setup.sh signin-link";;
    status) ip="$(vm_ip)"; [ -n "$ip" ] || { say "No VM"; exit 0; }; describe
            ssh_vm "$ip" "cd /opt/valuepulse/\$([ -d /opt/valuepulse/app ] && echo app/deploy || echo deploy) && sudo docker compose ps --format 'table {{.Name}}\t{{.Status}}'";;
    ssh) ip="$(vm_ip)"; ssh -i "$SSH_KEY" "$VM_USER@$ip";;
    logs) ip="$(vm_ip)"; ssh_vm "$ip" "cd /opt/valuepulse/\$([ -d /opt/valuepulse/app ] && echo app/deploy || echo deploy) && sudo docker compose logs --tail 200 ${2:-}";;
    down) [ "$DRY_RUN" = 1 ] && { say "[dry run] would delete the $CLOUD VM and its resources, and the DNS records"; exit 0; }
          destroy; "$DEPLOY/scripts/dns.sh" delete "$(app_domain "$CLOUD")" || true;;
    *) sed -n '2,9p' "$0"; exit 1;;
  esac
}

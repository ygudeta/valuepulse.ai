#!/usr/bin/env bash
# Shared steps for the per-cloud scripts (aws.sh, gcp.sh, azure.sh). The cloud script defines:
#   CLOUD, create (make or reuse the VM), vm_ip (print its public IP), destroy (delete everything), describe (status line)
. "$(dirname "${BASH_SOURCE[0]}")/common.sh"

ship() { # ip, with-data(0/1), setup args
  local ip="$1"
  "$DEPLOY/scripts/make-env.sh" "$CLOUD" "$ip"
  if [ "$2" = 1 ]; then { [ -f "$OUT/data/postgres.dump" ] && [ "${REFRESH_DATA:-0}" = 0 ]; } || "$DEPLOY/scripts/snapshot.sh"; fi
  "$DEPLOY/scripts/bundle.sh"
  say "Copy to the VM (settings + extras; the VM fetches the code from GitHub)"
  local sha; sha="$(cat "$OUT/commit")"
  git -C "$REPO" show "$sha:deploy/remote/setup.sh" > "$OUT/setup.sh"
  scp_vm "$ip" "$OUT/extras.tar.gz" "$OUT/$CLOUD/.env" "$OUT/$CLOUD/secrets/appsettings.Production.json" "$OUT/setup.sh"
  ssh_vm "$ip" "test -f .ssh/repo_ro" || { scp_vm "$ip" "$REPO_KEY"; ssh_vm "$ip" "mv -f $(basename "$REPO_KEY") .ssh/repo_ro && chmod 600 .ssh/repo_ro"; }
  if [ "$2" = 1 ] || [[ "${3:-}" == *--databases* ]]; then
    "$DEPLOY/scripts/snapshot-extras.sh"
    ssh_vm "$ip" "rm -rf sample-extras; mkdir -p sample-extras && chmod 700 sample-extras"; scp_vm "$ip" "$OUT/sample-extras/"*; ssh_vm "$ip" "mv -f pg-*.dump mysql-*.sql.gz mssql-* oracle-extras.dmp.gz sample-extras/ 2>/dev/null; true"
  fi
  if [ "$2" = 1 ]; then ssh_vm "$ip" "mkdir -p data && chmod 700 data"; scp -C -o ServerAliveInterval=30 -o ServerAliveCountMax=10 -i "$SSH_KEY" "$OUT/data/"* "$VM_USER@$ip:data/"; fi
  say "Build and start on the VM (first time ~15–25 min)"
  ssh_vm "$ip" "sudo bash setup.sh --commit $sha ${3:-}"
}

summary() {
  local ip="$1" d="$CLOUD.$ROOT_DOMAIN"
  say "Checking https://$d"
  for i in $(seq 1 30); do curl -fsS "https://$d/api/health" >/dev/null 2>&1 && break; sleep 10; done
  curl -fsS "https://$d/api/health" >/dev/null 2>&1 && echo "  ✓ https://$d is up" || warn "https://$d not answering yet (certificate may still be issuing): ./scripts/$CLOUD.sh logs web"
  cat <<MSG

  App            https://$d
  Video          https://meet.$d          Webmail  https://mail.$d
  Trino / Spark  https://trino.$d   https://spark.$d   (user valuepulse, password: TOOLS_PASSWORD in deploy/.out/$CLOUD/.env)
  Airflow        https://airflow.$d        (user airflow, AIRFLOW_ADMIN_PASSWORD in the same file)
  CollabIQ mail  firstname.lastname@collabiq.$d
  VM             ssh -i $SSH_KEY $VM_USER@$ip
  Remove it all  ./scripts/$CLOUD.sh down

MSG
}

main() {
  case "${1:-}" in
    up)
      create; ip="$(vm_ip)"; [ -n "$ip" ] || die "no public IP"; say "Public IP $ip"
      "$DEPLOY/scripts/dns.sh" set "$CLOUD" "$ip" & local dnspid=$!
      ship "$ip" 1
      wait "$dnspid" || warn "DNS isn't resolving yet; HTTPS starts working once it does"
      summary "$ip";;
    redeploy) ip="$(vm_ip)"; [ -n "$ip" ] || die "no VM: run up"; ship "$ip" 0; summary "$ip";;
    databases) ip="$(vm_ip)"; [ -n "$ip" ] || die "no VM: run up"; ship "$ip" 0 --databases; summary "$ip";;
    fresh-data) ip="$(vm_ip)"; [ -n "$ip" ] || die "no VM: run up"; REFRESH_DATA=1 ship "$ip" 1 --fresh-data; summary "$ip";;
    status) ip="$(vm_ip)"; [ -n "$ip" ] || { say "No VM"; exit 0; }; describe
            ssh_vm "$ip" "cd /opt/valuepulse/deploy && sudo docker compose ps --format 'table {{.Name}}\t{{.Status}}'";;
    ssh) ip="$(vm_ip)"; ssh -i "$SSH_KEY" "$VM_USER@$ip";;
    logs) ip="$(vm_ip)"; ssh_vm "$ip" "cd /opt/valuepulse/deploy && sudo docker compose logs --tail 200 ${2:-}";;
    down) destroy; "$DEPLOY/scripts/dns.sh" delete "$CLOUD" || true;;
    *) sed -n '2,8p' "$0"; exit 1;;
  esac
}

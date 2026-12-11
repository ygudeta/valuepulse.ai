#!/usr/bin/env bash
# ValuePulse on Google Cloud: one Ubuntu 24.04 VM, everything in Docker, at https://$DOMAIN (settings: see common.sh).
#   gcp.sh up | redeploy | databases | signin-link | status | ssh | logs [service] | down   (fresh-data: DATA=snapshot only)
# Cost while it exists: n2-highmem-4 (4 vCPU, 32 GB) ≈ $0.26/h + 128 GB balanced disk + static IP.
# Sign in first: gcloud auth login. Project: GCP_PROJECT (default: gcloud's configured project; it needs billing).
. "$(dirname "$0")/lib-cloud.sh"
CLOUD=gcp
PROJECT="${GCP_PROJECT:-$(gcloud config get-value project 2>/dev/null || true)}"; REGION="${GCP_REGION:-us-central1}"; ZONE="${GCP_ZONE:-us-central1-a}"
TYPE="${GCP_TYPE:-n2-highmem-4}"; NAME="vp-gcp-test"
G() { gcloud --project "$PROJECT" --quiet "$@"; }
if [ "$DRY_RUN" != 1 ]; then
  command -v gcloud >/dev/null || die "gcloud not found"
  [ -n "$PROJECT" ] || die "set GCP_PROJECT (or gcloud config set project …)"
  G auth print-access-token >/dev/null 2>&1 || die "Sign in first: gcloud auth login"
fi

vm_ip() { G compute addresses describe "$NAME-ip" --region "$REGION" --format='value(address)' 2>/dev/null || true; }
describe() { G compute instances describe "$NAME" --zone "$ZONE" --format='table(name,machineType.basename(),status,networkInterfaces[0].accessConfigs[0].natIP)'; }

create() {
  ensure_ssh_key
  if G compute instances describe "$NAME" --zone "$ZONE" >/dev/null 2>&1; then say "VM $NAME exists"; return; fi
  say "Compute API, static IP, firewall (SSH from this computer only; web, mail, video open)"
  G services enable compute.googleapis.com
  G compute addresses describe "$NAME-ip" --region "$REGION" >/dev/null 2>&1 || G compute addresses create "$NAME-ip" --region "$REGION"
  G compute firewall-rules describe "$NAME-ssh" >/dev/null 2>&1 || G compute firewall-rules create "$NAME-ssh" --allow tcp:22 --source-ranges "$(my_ip)/32" --target-tags "$NAME"
  G compute firewall-rules describe "$NAME-public" >/dev/null 2>&1 || G compute firewall-rules create "$NAME-public" --allow tcp:80,tcp:443,tcp:25,udp:10000 --source-ranges 0.0.0.0/0 --target-tags "$NAME"
  say "VM $NAME: Ubuntu 24.04, $TYPE, 128 GB"
  G compute instances create "$NAME" --zone "$ZONE" --machine-type "$TYPE" \
    --image-family ubuntu-2404-lts-amd64 --image-project ubuntu-os-cloud --boot-disk-size 128GB --boot-disk-type pd-balanced \
    --address "$(vm_ip)" --tags "$NAME" --labels app=valuepulse,purpose=test \
    --metadata "ssh-keys=$VM_USER:$(cat "$SSH_KEY.pub")"
  ip="$(vm_ip)"; for i in $(seq 1 30); do ssh_vm "$ip" true 2>/dev/null && break; sleep 10; done
}

destroy() {
  say "Deleting VM, static IP and firewall rules"
  G compute instances delete "$NAME" --zone "$ZONE" 2>/dev/null || true
  G compute addresses delete "$NAME-ip" --region "$REGION" 2>/dev/null || true
  G compute firewall-rules delete "$NAME-ssh" "$NAME-public" 2>/dev/null || true
  say "Google Cloud resources removed"
}
main "$@"

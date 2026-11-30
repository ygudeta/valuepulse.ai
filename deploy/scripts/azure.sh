#!/usr/bin/env bash
# ValuePulse test environment on Azure: https://azure.valuepulse.ai (one Ubuntu 24.04 VM, everything in Docker).
#   azure.sh up        create the VM (or reuse it), DNS, copy data + code, build, start   (~30 min first time)
#   azure.sh redeploy  new code only (keeps the data)          azure.sh fresh-data  replace data with a new snapshot
#   azure.sh status | ssh | logs [service]                     azure.sh down        delete everything (VM, disk, IP, DNS)
# Cost while it exists: Standard_E4s_v6 (4 vCPU, 32 GB) ≈ $0.25/h + 128 GB disk + static IP. (New subscriptions often
# have no quota for older families; check: az vm list-usage -l eastus2 -o table)
. "$(dirname "$0")/common.sh"
CLOUD=azure
LOCATION="${AZ_LOCATION:-eastus2}"; RG="${AZ_RG:-rg-valuepulse-test}"; VM="${AZ_VM:-vp-azure-test}"; SIZE="${AZ_SIZE:-Standard_E4s_v6}"
command -v az >/dev/null || die "Azure CLI not found"
az account show >/dev/null 2>&1 || die "Sign in first: az login"

vm_ip() { az network public-ip show -g "$RG" -n "$VM-ip" --query ipAddress -o tsv 2>/dev/null || true; }

create() {
  ensure_ssh_key
  if az vm show -g "$RG" -n "$VM" >/dev/null 2>&1; then say "VM $VM exists"; return; fi
  # a subscription that has never run a VM must register the compute and network services once (free)
  for p in Microsoft.Compute Microsoft.Network; do
    if [ "$(az provider show -n $p --query registrationState -o tsv)" != Registered ]; then
      say "Registering $p (one time, a few minutes)"; az provider register -n $p --wait -o none
    fi
  done
  say "Resource group $RG ($LOCATION)"
  az group create -n "$RG" -l "$LOCATION" --tags app=valuepulse purpose=test -o none
  say "Network: static IP, firewall (SSH from this computer only; web, mail, video open)"
  az network public-ip create -g "$RG" -n "$VM-ip" --sku Standard --allocation-method Static -o none
  az network nsg create -g "$RG" -n "$VM-nsg" -o none
  me="$(my_ip)"
  az network nsg rule create -g "$RG" --nsg-name "$VM-nsg" -n ssh --priority 100 --protocol Tcp --destination-port-ranges 22 --source-address-prefixes "$me/32" -o none
  az network nsg rule create -g "$RG" --nsg-name "$VM-nsg" -n web --priority 110 --protocol Tcp --destination-port-ranges 80 443 -o none
  az network nsg rule create -g "$RG" --nsg-name "$VM-nsg" -n smtp --priority 120 --protocol Tcp --destination-port-ranges 25 -o none
  az network nsg rule create -g "$RG" --nsg-name "$VM-nsg" -n jitsi --priority 130 --protocol Udp --destination-port-ranges 10000 -o none
  say "VM $VM: Ubuntu 24.04, $SIZE, 128 GB disk"
  nvme=""; [[ "$SIZE" == *_v6 || "$SIZE" == *_v7 ]] && nvme="--disk-controller-type NVMe"   # v6/v7 sizes are NVMe-only
  az vm create -g "$RG" -n "$VM" --image Canonical:ubuntu-24_04-lts:server:latest --size "$SIZE" \
    --admin-username "$VM_USER" --ssh-key-values "$SSH_KEY.pub" --public-ip-address "$VM-ip" --nsg "$VM-nsg" \
    --os-disk-size-gb 128 --storage-sku StandardSSD_LRS --tags app=valuepulse purpose=test $nvme -o none
  ip="$(vm_ip)"
  for i in $(seq 1 30); do ssh_vm "$ip" true 2>/dev/null && break; sleep 10; done
}

ship() { # ip, with-data(0/1), setup args
  local ip="$1"
  "$DEPLOY/scripts/make-env.sh" "$CLOUD" "$ip"
  [ "$2" = 1 ] && { [ -f "$OUT/data/postgres.dump" ] && [ "${REFRESH_DATA:-0}" = 0 ] || "$DEPLOY/scripts/snapshot.sh"; }
  "$DEPLOY/scripts/bundle.sh"
  say "Copy to the VM"
  scp_vm "$ip" "$OUT/bundle.tar.gz" "$OUT/$CLOUD/.env" "$OUT/$CLOUD/secrets/appsettings.Production.json"
  tar -xzOf "$OUT/bundle.tar.gz" ./deploy/remote/setup.sh > "$OUT/setup.sh"; scp_vm "$ip" "$OUT/setup.sh"
  if [ "$2" = 1 ]; then ssh_vm "$ip" "mkdir -p data && chmod 700 data"; scp -i "$SSH_KEY" "$OUT/data/"* "$VM_USER@$ip:data/"; fi
  say "Build and start on the VM (first time ~15–25 min)"
  ssh_vm "$ip" "sudo bash setup.sh ${3:-}"
}

summary() {
  local ip="$1" d="$CLOUD.$ROOT_DOMAIN"
  say "Checking https://$d"
  for i in $(seq 1 30); do curl -fsS "https://$d/api/health" >/dev/null 2>&1 && break; sleep 10; done
  curl -fsS "https://$d/api/health" >/dev/null 2>&1 && echo "  ✓ https://$d is up" || warn "https://$d not answering yet (certificate may still be issuing): ./scripts/azure.sh logs web"
  cat <<MSG

  App            https://$d
  Video          https://meet.$d          Webmail  https://mail.$d
  Trino / Spark  https://trino.$d   https://spark.$d   (user valuepulse, password: TOOLS_PASSWORD in deploy/.out/$CLOUD/.env)
  Airflow        https://airflow.$d        (user airflow, AIRFLOW_ADMIN_PASSWORD in the same file)
  CollabIQ mail  firstname.lastname@collabiq.$d
  VM             ssh -i $SSH_KEY $VM_USER@$ip
  Remove it all  ./scripts/azure.sh down

MSG
}

case "${1:-}" in
  up)
    create; ip="$(vm_ip)"; say "Public IP $ip"
    "$DEPLOY/scripts/dns.sh" set "$CLOUD" "$ip" &
    dnspid=$!
    ship "$ip" 1
    wait "$dnspid" || warn "DNS isn't resolving yet; HTTPS starts working once it does"
    summary "$ip";;
  redeploy) ip="$(vm_ip)"; [ -n "$ip" ] || die "no VM: run up"; ship "$ip" 0; summary "$ip";;
  fresh-data) ip="$(vm_ip)"; [ -n "$ip" ] || die "no VM: run up"; REFRESH_DATA=1 ship "$ip" 1 --fresh-data; summary "$ip";;
  status) ip="$(vm_ip)"; [ -n "$ip" ] || { say "No VM"; exit 0; }; az vm show -d -g "$RG" -n "$VM" --query "{vm:name, size:hardwareProfile.vmSize, state:powerState, ip:publicIps}" -o table; ssh_vm "$ip" "cd /opt/valuepulse/deploy && sudo docker compose ps --format 'table {{.Name}}\t{{.Status}}'";;
  ssh) ip="$(vm_ip)"; ssh -i "$SSH_KEY" "$VM_USER@$ip";;
  logs) ip="$(vm_ip)"; ssh_vm "$ip" "cd /opt/valuepulse/deploy && sudo docker compose logs --tail 200 ${2:-}";;
  down)
    say "Deleting resource group $RG (VM, disk, IP, firewall) and DNS records"
    az group delete -n "$RG" --yes --no-wait
    "$DEPLOY/scripts/dns.sh" delete "$CLOUD" || true
    say "Deletion started; Azure finishes it in a few minutes";;
  *) sed -n '2,7p' "$0"; exit 1;;
esac

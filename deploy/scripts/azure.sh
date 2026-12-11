#!/usr/bin/env bash
# ValuePulse on Azure: one Ubuntu 24.04 VM, everything in Docker, at https://$DOMAIN (settings: see common.sh).
#   azure.sh up        create the VM (or reuse it), DNS, build from the repository, start   (~30 min first time)
#   azure.sh redeploy  new code only (keeps the data)          azure.sh databases  (re)load the sample databases
#   azure.sh signin-link | status | ssh | logs [service]       azure.sh fresh-data  (DATA=snapshot only)
#   azure.sh down      delete everything (VM, disk, IP; DNS records with GoDaddy)      DRY_RUN=1: show, change nothing
# Cost while it exists: Standard_E4s_v6 (4 vCPU, 32 GB) ≈ $0.25/h + 128 GB disk + static IP. (New subscriptions often
# have no quota for older families; check: az vm list-usage -l eastus2 -o table)
. "$(dirname "$0")/lib-cloud.sh"
CLOUD=azure
LOCATION="${AZ_LOCATION:-eastus2}"; RG="${AZ_RG:-rg-valuepulse-test}"; VM="${AZ_VM:-vp-azure-test}"; SIZE="${AZ_SIZE:-Standard_E4s_v6}"
if [ "$DRY_RUN" != 1 ]; then
  command -v az >/dev/null || die "Azure CLI not found"
  az account show >/dev/null 2>&1 || die "Sign in first: az login"
fi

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

describe() { az vm show -d -g "$RG" -n "$VM" --query "{vm:name, size:hardwareProfile.vmSize, state:powerState, ip:publicIps}" -o table; }

destroy() {
  say "Deleting resource group $RG (VM, disk, IP, firewall)"
  az group delete -n "$RG" --yes --no-wait
  say "Deletion started; Azure finishes it in a few minutes"
}
main "$@"

---
title: "Sleep and wake a demo VM"
description: "Cut the cost of a demo or test VM: deallocate it when nobody uses it and start it again from a wake link."
---

A demo or test environment is often idle for days. On Azure, a deallocated VM costs only its disk and public IP
(about $10 a month for a typical single-VM environment), instead of the hourly compute price. This page describes a
pattern that puts the VM to sleep on its own and wakes it from a link.

It has three parts:

1. An **idle watcher** on the VM that deallocates it after 10 idle minutes.
2. A **managed identity** that lets the VM deallocate itself, and nothing else.
3. A **wake page** on Azure Functions that starts the VM and sends the visitor to the site once it's ready.

The scripts aren't part of the deploy kit yet. The examples below are generic: replace the example names
(`rg-example`, `vm-example`, `vp-wake-xxxx`) with your own.

> **Warning:** use this only for demo and test environments. Scheduled background jobs only run while the VM is
> awake, and mail sent to CollabIQ while it sleeps isn't received.

## Before you start

- A single-VM environment deployed with the kit. See [Deploy to Azure](azure.md).
- The Azure CLI, signed in with rights to assign roles on the VM and create a function app.
- `jq` and `curl` on the VM (the kit's Ubuntu image has `curl`; install `jq` with `apt`).

## How idle is measured

The watcher runs every minute and decides whether that minute was **active**:

- An SSH session is open, **or**
- A client IP holds an HTTPS connection to the site in this sample **and** held one in the previous sample (one
  minute earlier). Requiring two samples ignores one-off probes and scanners.

After **10 idle minutes in a row**, the VM deallocates itself. For **15 minutes after boot** it never sleeps, so a
fresh wake isn't undone before the first visitor arrives.

The site's HTTPS connections end in the `vp-web` (Caddy) container, so the check reads that container's sockets with
`nsenter`. The host's own socket table doesn't show them because Docker forwards published ports with NAT.

## Give the VM permission to deallocate itself

1. Turn on the VM's system-assigned managed identity:

   ```bash
   az vm identity assign -g rg-example -n vm-example
   ```

2. Give that identity **Virtual Machine Contributor** on the VM only, not on the resource group or subscription:

   ```bash
   VM_ID=$(az vm show -g rg-example -n vm-example --query id -o tsv)
   PRINCIPAL=$(az vm show -g rg-example -n vm-example --query identity.principalId -o tsv)
   az role assignment create --assignee-object-id "$PRINCIPAL" --assignee-principal-type ServicePrincipal \
     --role "Virtual Machine Contributor" --scope "$VM_ID"
   ```

## Install the idle watcher

1. On the VM, save the script below as `/usr/local/sbin/vp-idle-check` and make it executable
   (`sudo chmod 755 /usr/local/sbin/vp-idle-check`).

   ```bash
   #!/usr/bin/env bash
   # Deallocates this Azure VM after IDLE_LIMIT idle minutes. Runs once a minute from a systemd timer.
   set -euo pipefail
   IDLE_LIMIT=10          # idle minutes before sleeping
   GRACE_MIN=15           # never sleep this soon after boot
   WEB_CONTAINER=vp-web   # the container that terminates HTTPS
   STATE=/var/lib/vp-idle; mkdir -p "$STATE"

   # 1. grace period after boot
   up_min=$(( $(cut -d. -f1 /proc/uptime) / 60 ))
   if (( up_min < GRACE_MIN )); then echo 0 > "$STATE/idle"; exit 0; fi

   # 2. SSH sessions
   ssh_sessions=$(ss -Htn state established '( sport = :22 )' | wc -l)

   # 3. client IPs with an HTTPS connection now, inside the web container's network namespace
   pid=$(docker inspect -f '{{.State.Pid}}' "$WEB_CONTAINER" 2>/dev/null || echo 0)
   now=$(mktemp)
   if [[ "$pid" != 0 ]]; then
     nsenter -t "$pid" -n ss -Htn state established '( sport = :443 )' \
       | awk '{print $4}' | sed 's/:[0-9]*$//' | sort -u > "$now"
   fi
   touch "$STATE/https-prev"
   held=$(comm -12 "$now" "$STATE/https-prev" | wc -l)   # IPs present in both samples
   mv "$now" "$STATE/https-prev"

   # 4. count idle minutes
   if (( ssh_sessions > 0 || held > 0 )); then echo 0 > "$STATE/idle"; exit 0; fi
   idle=$(( $(cat "$STATE/idle" 2>/dev/null || echo 0) + 1 ))
   echo "$idle" > "$STATE/idle"
   (( idle < IDLE_LIMIT )) && exit 0

   # 5. deallocate ourselves with the managed identity
   echo 0 > "$STATE/idle"
   meta=$(curl -s -H Metadata:true "http://169.254.169.254/metadata/instance/compute?api-version=2021-02-01")
   sub=$(jq -r .subscriptionId <<<"$meta"); rg=$(jq -r .resourceGroupName <<<"$meta"); vm=$(jq -r .name <<<"$meta")
   token=$(curl -s -H Metadata:true \
     "http://169.254.169.254/metadata/identity/oauth2/token?api-version=2018-02-01&resource=https://management.azure.com/" \
     | jq -r .access_token)
   logger -t vp-idle "idle for $IDLE_LIMIT minutes: deallocating $vm"
   curl -s -X POST -H "Authorization: Bearer $token" -H "Content-Length: 0" \
     "https://management.azure.com/subscriptions/$sub/resourceGroups/$rg/providers/Microsoft.Compute/virtualMachines/$vm/deallocate?api-version=2024-07-01"
   ```

2. Save the service and timer:

   ```ini
   # /etc/systemd/system/vp-idle-check.service
   [Unit]
   Description=Deallocate this VM when idle

   [Service]
   Type=oneshot
   ExecStart=/usr/local/sbin/vp-idle-check
   ```

   ```ini
   # /etc/systemd/system/vp-idle-check.timer
   [Unit]
   Description=Check for idle every minute

   [Timer]
   OnBootSec=1min
   OnUnitActiveSec=1min
   AccuracySec=5s

   [Install]
   WantedBy=timers.target
   ```

3. Start it:

   ```bash
   sudo systemctl daemon-reload
   sudo systemctl enable --now vp-idle-check.timer
   ```

4. Watch it decide: `journalctl -t vp-idle -f` and `cat /var/lib/vp-idle/idle`.

## Create the wake page

The wake page is a small HTTP function. When someone opens its link, it starts the VM (if it isn't running), shows a
"waking up" page that polls, and redirects to the site as soon as the site's `/api/health` answers.

1. Create a function app on the **Flex Consumption** plan, with a system-assigned identity:

   ```bash
   az functionapp create -g rg-example -n vp-wake-xxxx --flexconsumption-location eastus2 \
     --runtime python --runtime-version 3.11 --storage-account stwakexxxx --assign-identity '[system]'
   ```

2. Give the function app's identity **Virtual Machine Contributor** on the VM only (same commands as above, with the
   function app's principal id).
3. Deploy an HTTP-triggered function with **function** auth level. Its logic:
   - Read the VM's power state (`instanceView`). If it's deallocated or stopped, call `start`.
   - Return an HTML page that says the environment is waking up and polls the function every few seconds.
   - On each poll, request the site's `/api/health`. When it answers `200`, redirect the browser to the site.
4. Share the wake link with the function key: `https://vp-wake-xxxx.azurewebsites.net/api/wake?code=` followed by the
   key from `az functionapp function keys list`.

> **Note:** keep the function key out of public pages. Anyone with the link can start the VM (but nothing else).

## Helper commands

On your workstation, two shell functions save typing:

```bash
vp-wake()  { az vm start      -g rg-example -n vm-example --no-wait && echo "starting; open the site in ~2 minutes"; }
vp-sleep() { az vm deallocate -g rg-example -n vm-example --no-wait && echo "deallocating"; }
```

## What to expect

- **Wake time:** about 1 minute 45 seconds from opening the wake link to the site loading (VM boot, containers
  starting, the API answering `/api/health`).
- **Cost while asleep:** the disk and the public IP only, about $10 a month. Use a static public IP so the DNS records
  stay valid across sleeps.
- **Visiting the site while asleep times out.** The browser just waits; there is nothing on the VM to answer. Always
  use the wake link first.
- **Scheduled background jobs** only run while the VM is awake.

## Related

- [Deploy to Azure](azure.md)
- [Operations](operations.md) — cost control and backups
- [Environments](environments.md)

---
title: Azure
description: Deploy and operate a ValuePulse environment on Azure with scripts/azure.sh — prerequisites, commands, resources created, cost, teardown, troubleshooting and the recommended production architecture.
---
`deploy/scripts/azure.sh` creates one Ubuntu 24.04 VM in its own resource group and runs ValuePulse on it in Docker.
Read [Environments](environments.md) first if you run more than one environment.

## Prerequisites

- **Azure CLI** (`az`), signed in: `az login`, then `az account set --subscription "<subscription>"`. The script stops
  with "Sign in first: az login" otherwise.
- **Quota** for 4 vCPUs of the chosen size family in the region. New subscriptions often have no quota for older
  families; check with:
  ```bash
  az vm list-usage -l eastus2 -o table
  ```
  The default size `Standard_E4s_v6` is NVMe-only; the script adds `--disk-controller-type NVMe` automatically for
  `*_v6` and `*_v7` sizes.
- **Resource providers.** A subscription that has never run a VM must register `Microsoft.Compute` and
  `Microsoft.Network`; the script does this itself the first time (free, a few minutes).
- **DNS** for your `ROOT_DOMAIN` (see [DNS records](#dns-records)).
- **Workstation tools and repository access** as in [Environments](environments.md#known-limitations-of-the-kit-for-multiple-environments):
  your fork pushed to GitHub, a read-only deploy key on it (`REPO_KEY`, `REPO_URL`), and the commit to deploy checked
  out in `REPO`.
- **Sign-in redirect URIs** registered for the environment's address:
  - Google OAuth client: authorized origin `https://azure.example.com`, redirect URI
    `https://azure.example.com/signin-google`
  - Microsoft app registration: Web redirect URI `https://azure.example.com/signin-microsoft`

## Settings

| Variable | Default | Meaning |
|---|---|---|
| `AZ_LOCATION` | `eastus2` | Region |
| `AZ_RG` | `rg-valuepulse-test` | Resource group (created; **deleted entirely by `down`**) |
| `AZ_VM` | `vp-azure-test` | VM name; also prefixes `<vm>-ip` and `<vm>-nsg` |
| `AZ_SIZE` | `Standard_E4s_v6` | VM size (4 vCPU, 32 GB) |
| `ROOT_DOMAIN` | — set it | App address is `azure.<ROOT_DOMAIN>` |

## Commands

Run from the `deploy/` folder of the workspace.

| Command | What it does |
|---|---|
| `scripts/azure.sh up` | Creates the VM if it doesn't exist (reuses it otherwise), sets DNS in the background, generates settings, snapshots local data if none is saved yet, bundles, copies to the VM, builds and starts. First run ≈30 minutes, plus ≈30–45 minutes of sample database loading. |
| `scripts/azure.sh redeploy` | New code only: settings + extras + the current pushed commit; data is kept. |
| `scripts/azure.sh fresh-data` | Takes a **new** snapshot of local development data and **replaces** the VM's Postgres, ArangoDB and Qdrant data with it (`pg_restore --clean`). Destructive: back up first. |
| `scripts/azure.sh databases` | Rebuilds the sample source databases on a running VM (and re-applies the sample extras). |
| `scripts/azure.sh status` | VM name, size, power state, IP, and the state of every container. |
| `scripts/azure.sh ssh` | Opens an SSH session as `vpadmin`. |
| `scripts/azure.sh logs [service]` | Last 200 log lines of all containers, or one Compose service (`web`, `api`, `postgres`, …). |
| `scripts/azure.sh down` | Deletes the whole resource group (`--no-wait`) and removes or lists the DNS records. |

`redeploy`, `databases` and `fresh-data` stop with "no VM: run up" if the VM's public IP doesn't exist.

### What `up` creates

| Resource | Name | Details |
|---|---|---|
| Resource group | `$AZ_RG` | Tags `app=valuepulse purpose=test` |
| Public IP | `$AZ_VM-ip` | Standard SKU, static |
| Network security group | `$AZ_VM-nsg` | `ssh` TCP 22 from the workstation's current public IP `/32` (priority 100); `web` TCP 80, 443 (110); `smtp` TCP 25 (120); `jitsi` UDP 10000 (130) |
| Virtual machine | `$AZ_VM` | `Canonical:ubuntu-24_04-lts:server:latest`, `$AZ_SIZE`, admin `vpadmin` with the SSH key `SSH_KEY`, 128 GB `StandardSSD_LRS` OS disk |

On the VM, `setup.sh` installs Docker, creates an 8 GB swap file, sets `vm.max_map_count=262144`, clones the
repository into `/opt/valuepulse/src` and runs the Compose project from `/opt/valuepulse/deploy`.

At the end, `up` and `redeploy` wait up to five minutes for `https://azure.<ROOT_DOMAIN>/api/health` and print the
addresses (app, video, webmail, consoles, mail domain, SSH command).

## DNS records

`scripts/dns.sh` needs these records pointing at the VM's public IP (TTL 30 minutes):

| Type | Name (relative to `ROOT_DOMAIN`) | Value |
|---|---|---|
| A | `azure` | VM IP |
| A | `meet.azure`, `mail.azure`, `trino.azure`, `spark.azure`, `airflow.azure` | VM IP |
| MX | `collabiq.azure` | `mail.azure.<ROOT_DOMAIN>`, priority 10 |

If the domain is on GoDaddy and `local-dev/secrets/godaddy.env` holds `GODADDY_KEY` and `GODADDY_SECRET`, the script
creates them through the GoDaddy API. Otherwise it prints the records to add by hand in your DNS provider (Azure DNS
or any other) and checks every 20 seconds, for up to an hour, until `azure.<ROOT_DOMAIN>` and
`meet.azure.<ROOT_DOMAIN>` resolve to the IP via 1.1.1.1. `up` continues deploying meanwhile; HTTPS starts working
once DNS resolves and Caddy obtains certificates. Wildcard records are not used.

## Cost

`Standard_E4s_v6` ≈ **$0.25 per hour** while the VM exists, plus the 128 GB disk and the static IP (≈ $185–200 per
month if left on). A stopped-but-allocated VM still costs; deallocating stops compute charges but the kit has no
command for it — use `down` for idle dev and UAT.

## Teardown

```bash
scripts/azure.sh down
```

This runs `az group delete -n $AZ_RG --yes --no-wait` — **everything in the resource group is deleted**, including the
disk and its data — and then removes the DNS records (GoDaddy API) or prints which ones to delete by hand. Never point
`AZ_RG` at a resource group that holds anything else. Deletion finishes in Azure a few minutes later; check with
`az group show -n $AZ_RG`.

## Troubleshooting

| Message or symptom | Cause and fix |
|---|---|
| `Azure CLI not found` / `Sign in first: az login` | Install the CLI; `az login`; check `az account show`. |
| VM creation fails on quota | Request quota for the size family in the region, or set `AZ_SIZE` / `AZ_LOCATION`. |
| `commit … isn't on GitHub yet: push it first` | The VM fetches the commit from GitHub; push the branch or tag's commit. |
| `the repository has uncommitted changes …` (warning) | Only the last commit is deployed; commit and push if you meant to include them. |
| `no ANTHROPIC_API_KEY …` / `no OPENAI_API_KEY …` (warnings) | AI, transcripts and dictation will fail until the keys are provided. |
| `no WorkIQ editor bundles …` (warning) | Documents, sheets and decks won't open; build the editor bundles before deploying. |
| `DNS still doesn't resolve … after an hour` | Add or fix the records in [DNS records](#dns-records), then `redeploy`. |
| `https://… not answering yet (certificate may still be issuing)` | Wait for DNS; then `scripts/azure.sh logs web` for Caddy's certificate errors. |
| `API not healthy yet; last log lines:` (from `setup.sh`) | `scripts/azure.sh logs api`; usually settings (`appsettings.Production.json`) or a database not ready. |
| `Sample databases didn't finish loading; retry: <cloud>.sh databases` | Run `scripts/azure.sh databases`. |
| SSH times out | Your public IP changed since the VM was created. Update the NSG rule: `az network nsg rule update -g $AZ_RG --nsg-name $AZ_VM-nsg -n ssh --source-address-prefixes <your-ip>/32`. |

## Production hardening (recommended)

> **Guidance only.** Nothing in this section is created or run by `azure.sh` today. It is the target architecture for
> a production installation; build it with your infrastructure-as-code tool (Bicep or Terraform).

- **Subscriptions:** one per environment (dev, UAT, prod) under a management group, with budgets and alerts.
- **Images:** build once in CI and push to **Azure Container Registry** (`api`, `web`, `sqlglot`, `decisioniq`,
  `trino`, `spark`), tagged with the git SHA and the release tag. Environments pull by digest; nothing is built on a
  server.
- **Compute:** **Azure Container Apps** (one environment per stage, VNet-integrated). Run the API with at least two
  replicas behind Container Apps ingress (or Front Door / Application Gateway with WAF for the public edge); internal
  services (SQLGlot, DecisionIQ, Gotenberg, Trino, Spark) with internal ingress only. Keep long-lived connections
  (chat hubs, Arrow streams) in mind when setting ingress timeouts.
- **Postgres:** **Azure Database for PostgreSQL Flexible Server** (zone-redundant HA in prod, private access,
  point-in-time restore). Databases `valuepulse` and `valuepulse_jobs`.
- **ArangoDB and Qdrant:** containers with Azure Files / managed disks for storage, or the vendors' managed services;
  back them up on a schedule.
- **Secrets:** **Key Vault**, referenced by Container Apps through a managed identity; no `.env` files. See
  [Secrets](secrets.md).
- **DNS and TLS:** Azure DNS zone; managed certificates.
- **Pipeline:** GitHub Actions with OIDC federation to Azure; GitHub Environments `dev`, `uat`, `prod` with required
  reviewers on `prod`; a **migrations step** (the idempotent EF script) as its own job before the new revision takes
  traffic; **blue/green** with Container Apps revisions (deploy a new revision at 0 % traffic, smoke test it, shift
  traffic, keep the previous revision for instant rollback). See [Releases](releases.md#production-hardening-recommended).
- **Observability:** Log Analytics workspace and Azure Monitor alerts on the API health endpoint, 5xx rate, database
  CPU and storage.
- **CollabIQ:** inbound mail needs a public MX on port 25; outbound mail to external addresses needs a relay and
  SPF/DKIM, which the kit does not configure.

---
title: Google Cloud
description: Deploy and operate a ValuePulse environment on Google Cloud with scripts/gcp.sh — prerequisites, commands, resources created, cost, teardown, troubleshooting and the recommended production architecture.
---
`deploy/scripts/gcp.sh` creates one Ubuntu 24.04 Compute Engine VM with a static IP and runs ValuePulse on it in
Docker. Read [Environments](environments.md) first if you run more than one environment.

## Prerequisites

- **Google Cloud CLI** (`gcloud`), signed in: `gcloud auth login`. The script stops with
  "Sign in first: gcloud auth login" if it can't get an access token.
- **A project with billing enabled.** Always set `GCP_PROJECT`: the script's built-in default is not your project.
- **Quota** for 4 N2 vCPUs in the region (IAM & Admin → Quotas).
- **DNS** for your `ROOT_DOMAIN` (see [DNS records](#dns-records)).
- **Workstation tools and repository access** as in [Environments](environments.md#known-limitations-of-the-kit-for-multiple-environments).
- **Sign-in redirect URIs** for `https://gcp.example.com/signin-google` (plus the authorized origin) and
  `https://gcp.example.com/signin-microsoft`.

## Settings

| Variable | Default | Meaning |
|---|---|---|
| `GCP_PROJECT` | a vendor project — **set it** | Project for every `gcloud` call |
| `GCP_REGION` | `us-central1` | Region of the static IP |
| `GCP_ZONE` | `us-central1-a` | Zone of the VM |
| `GCP_TYPE` | `n2-highmem-4` | Machine type (4 vCPU, 32 GB) |
| `ROOT_DOMAIN` | — set it | App address is `gcp.<ROOT_DOMAIN>` |

The resource name `vp-gcp-test` is fixed in the script. Separate environments by project.

## Commands

| Command | What it does |
|---|---|
| `scripts/gcp.sh up` | Creates the VM if it doesn't exist (reuses it otherwise), sets DNS in the background, generates settings, snapshots local data if none is saved, bundles, copies, builds and starts. First run ≈30 minutes, plus ≈30–45 minutes of sample database loading. |
| `scripts/gcp.sh redeploy` | New code only; data kept. |
| `scripts/gcp.sh fresh-data` | New local snapshot; **replaces** the VM's Postgres, ArangoDB and Qdrant data. Back up first. |
| `scripts/gcp.sh databases` | Rebuilds the sample source databases. |
| `scripts/gcp.sh status` | Name, machine type, status, external IP, and every container's state. |
| `scripts/gcp.sh ssh` | SSH session as `vpadmin`. |
| `scripts/gcp.sh logs [service]` | Last 200 log lines of all containers or one service. |
| `scripts/gcp.sh down` | Deletes the VM, the static IP and both firewall rules, then removes or lists the DNS records. |

### What `up` creates

| Resource | Name | Details |
|---|---|---|
| API | `compute.googleapis.com` | Enabled on the project |
| Static external IP | `vp-gcp-test-ip` (regional) | |
| Firewall rule | `vp-gcp-test-ssh` | TCP 22 from the workstation's current public IP `/32`, target tag `vp-gcp-test` |
| Firewall rule | `vp-gcp-test-public` | TCP 80, 443, 25 and UDP 10000 from `0.0.0.0/0`, target tag `vp-gcp-test` |
| VM | `vp-gcp-test` | Image family `ubuntu-2404-lts-amd64`, `$GCP_TYPE`, 128 GB `pd-balanced` boot disk, the static IP, labels `app=valuepulse,purpose=test`, the `vpadmin` SSH key in instance metadata |

The VM uses the project's `default` network. Check that network's own rules: a project's default network can include
`default-allow-ssh` (TCP 22 from anywhere), which would override the "SSH from this computer only" intent. Remove or
narrow it for any environment that matters.

## DNS records

| Type | Name (relative to `ROOT_DOMAIN`) | Value |
|---|---|---|
| A | `gcp` | Static IP |
| A | `meet.gcp`, `mail.gcp`, `trino.gcp`, `spark.gcp`, `airflow.gcp` | Static IP |
| MX | `collabiq.gcp` | `mail.gcp.<ROOT_DOMAIN>`, priority 10 |

`scripts/dns.sh` creates them through the GoDaddy API when `local-dev/secrets/godaddy.env` exists; otherwise it prints
them for you to add (in Cloud DNS or any provider) and waits up to an hour for them to resolve.

## Cost

`n2-highmem-4` ≈ **$0.26 per hour** while the VM exists, plus the 128 GB balanced disk and the static IP (≈ $190–200
per month if left on, before sustained-use discounts). Use `down` for idle dev and UAT.

## Teardown

```bash
scripts/gcp.sh down
```

Deletes the VM (its boot disk goes with it), the static IP and the two firewall rules, each ignoring "not found", then
removes or prints the DNS records. Verify:

```bash
gcloud --project "$GCP_PROJECT" compute instances list --filter=name=vp-gcp-test
gcloud --project "$GCP_PROJECT" compute addresses list --filter=name=vp-gcp-test-ip
```

## Troubleshooting

| Message or symptom | Cause and fix |
|---|---|
| `gcloud not found` / `Sign in first: gcloud auth login` | Install the CLI and sign in. |
| Errors about billing or a project you don't recognise | `GCP_PROJECT` isn't set; set it to your project. |
| Quota exceeded for `N2_CPUS` | Request quota in the region, or set `GCP_REGION`/`GCP_ZONE`/`GCP_TYPE`. |
| `commit … isn't on GitHub yet: push it first` | Push the commit. |
| `DNS still doesn't resolve … after an hour` | Add or fix the records, then `redeploy`. |
| `… not answering yet (certificate may still be issuing)` | Wait for DNS; `scripts/gcp.sh logs web`. |
| `API not healthy yet` | `scripts/gcp.sh logs api`. |
| `Sample databases didn't finish loading` | `scripts/gcp.sh databases`. |
| SSH times out | Your public IP changed: `gcloud compute firewall-rules update vp-gcp-test-ssh --source-ranges <your-ip>/32`. |
| Large uploads (data snapshot) stall | The copy to the VM uses `scp`; on a slow or unstable uplink, copy the snapshot from another cloud VM or retry `up` (the VM is reused). |

## Production hardening (recommended)

> **Guidance only.** Nothing in this section is created or run by `gcp.sh` today. Build it with Terraform or
> Infrastructure Manager.

- **Projects:** one per environment in a folder, with budgets and organisation policies.
- **Images:** build once in CI and push to **Artifact Registry**, tagged with the git SHA and release tag; deploy by
  digest; enable vulnerability scanning.
- **Compute:** **Cloud Run** services for the API (minimum instances ≥ 1 in prod, request timeout raised for
  long-lived chat and stream connections, session affinity on), web app and the stateless internal services (SQLGlot,
  DecisionIQ, Gotenberg) with internal ingress. Trino and Spark need long-running JVMs: GKE Autopilot or Compute
  Engine managed instance groups fit better than Cloud Run.
- **Postgres:** **Cloud SQL for PostgreSQL** (regional HA in prod, private IP, automated backups and point-in-time
  recovery).
- **ArangoDB and Qdrant:** GKE StatefulSets or VMs with persistent disks, or the vendors' managed services; scheduled
  backups to Cloud Storage.
- **Secrets:** **Secret Manager**, mounted into Cloud Run as environment variables or files via the service account.
  See [Secrets](secrets.md).
- **Edge and DNS:** external HTTPS load balancer with Google-managed certificates and Cloud Armor; Cloud DNS.
- **Pipeline:** GitHub Actions with Workload Identity Federation; GitHub Environments with required reviewers on
  `prod`; a **migrations step** as a Cloud Run job before the new revision; **blue/green** with Cloud Run revisions
  (deploy with no traffic, smoke test the revision URL, shift traffic, roll back by shifting it back). See
  [Releases](releases.md#production-hardening-recommended).
- **Observability:** Cloud Logging and Cloud Monitoring uptime checks on `/api/health`.
- **CollabIQ mail:** Google Cloud blocks outbound port 25; external delivery needs a relay with SPF/DKIM, which the kit
  does not configure.

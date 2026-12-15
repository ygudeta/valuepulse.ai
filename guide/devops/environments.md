---
title: Environments
description: Local dev, shared cloud dev, UAT and prod — purpose, data, access, sizing and cost, and how to keep a separate settings set for each with the deployment kit.
---
valuepulse is run in three environments. Code moves dev → UAT → prod as a tagged commit ([Releases](releases.md));
dashboards and data products move with `vpctl` ([content promotion](releases.md#promoting-content-with-vpctl)).

| | Dev (local) | Dev (shared cloud) | UAT | Prod |
|---|---|---|---|---|
| Purpose | Feature work on a laptop | Try a branch on real infrastructure; demos | Test a release candidate; business sign-off | Business use |
| How it runs | Docker + local processes (`local-dev/`) | Kit VM: `scripts/<cloud>.sh` | Kit VM | Kit VM today; managed services recommended |
| Data | Sample databases (BIRD dev set, DecisionIQ samples) | Copy of a developer's local data | **Masked** copy of prod | Real data |
| Who has access | The developer | Engineering | Engineering, testers, business approvers | Business users; operators by exception |
| Sizing | Laptop: 16 GB for Docker recommended | 4 vCPU / 32 GB / 128 GB | Same as prod or one size down | 4 vCPU / 32 GB / 128 GB minimum; see [scaling](operations.md#scaling) |
| Cost | — | ≈ $0.25–0.30 per hour while it exists | Same, during test cycles | ≈ $185–200 per month always on, per VM, before data transfer |
| Up time | When needed | Tear down when idle | Tear down between cycles | Always on |

Costs are the kit's own estimates for the default VM sizes (Standard_E4s_v6, r6i.xlarge, n2-highmem-4) plus a
128 GB disk and a static IP; check your cloud's pricing calculator for your region and discounts.

## Dev: local

Local development runs the API and web app as processes and the supporting services in Docker. Everything lives in
`local-dev/`.

| Piece | How to start | Address |
|---|---|---|
| Postgres 17 (embedded) | `local-dev/start-db.sh` (`stop` to stop) | `localhost:5433`, databases `valuepulse` and `valuepulse_jobs` |
| ArangoDB, Qdrant, SQLGlot, Gotenberg, DecisionIQ, Trino, Spark, S3-compatible storage + Polaris (local Iceberg catalog), Airflow | `cd local-dev/services && docker compose --env-file ../.env.services up -d` | 127.0.0.1 only: 8529, 6333/6334, 8000, 3010, 8001, 8088, 15002/4040, 8333, 8181/8182, 8080 |
| CollabIQ (mail, webmail, CalDAV, Jitsi) | `cd local-dev/collab && docker compose --env-file .env up -d` | SMTP 2587, IMAP 2143, webmail 8090, CalDAV 5232, Jitsi 8443 |
| Sample source databases | `~/local-databases` (its own `start.sh` / `stop.sh`) | Postgres 5434, MySQL 3307, SQL Server 1433, Oracle 1521 |
| API (.NET 9) | `local-dev/run-backend.sh` | `http://localhost:5276` |
| Web app (Vite) | `npx vite` in the web app folder | `https://localhost:7771` (API proxied under `/local-api`) |

`run-backend.sh` sets the local connection strings and sources `local-dev/dev-env.sh`, which points the API at the
local services using the credentials in `local-dev/.env.services` (variable names: `ARANGO_ROOT_PASSWORD`,
`QDRANT_API_KEY`, `AIRFLOW_ADMIN_PASSWORD`, `ICEBERG_S3_ACCESS_KEY`, `ICEBERG_S3_SECRET_KEY`, `POLARIS_ROOT_SECRET`,
`POLARIS_DB_PASSWORD`). AI keys come from `local-dev/.env.anthropic` (`ANTHROPIC_API_KEY`) and
`local-dev/.env.openai` (`OPENAI_API_KEY`). All of these files are private (mode 600) and never committed.

Database migrations are not applied on start-up in local dev: run `dotnet ef database update` from the backend
folder with the connection strings from `run-backend.sh`.

> **Note:** `start-db.sh` uses an embedded Postgres binary for macOS, on Apple Silicon and on Intel. On Linux and
> Windows run Postgres 17 on port 5433 yourself (for example in Docker).

## Dev: shared cloud

A shared cloud dev environment is a kit VM ([Azure](azure.md), [AWS](aws.md), [Google Cloud](gcp.md)). On first
`up` it receives a **copy of the operator's local development data** (`scripts/snapshot.sh`: the `valuepulse`
Postgres database, the ArangoDB `ValuePulse` database and the Qdrant `metadata_collection`) and builds the sample
source databases on the VM. This is what the kit was designed for: a realistic copy of dev in the cloud.

## UAT

UAT is where a release tag is tested before prod, by the same procedure that will deploy prod. Rules:

- Deploy only release tags (see [Releases](releases.md)).
- Use **masked production data**, never raw production data, and never a developer's laptop data.
- Point UAT's connections at UAT or read-only replicas of your sources, not at production write paths.
- Keep it the same size as prod when you do performance testing; otherwise one size down is fine.

**Masked copies are a manual procedure — the kit has no masking tool.** A workable approach:

1. Take a Postgres backup from prod ([Operations → Backups](operations.md#backups)).
2. Restore it into a private, short-lived Postgres container (not into UAT yet) and run your masking SQL: replace
   names, email addresses and free-text fields in user, CollabIQ (mailboxes, meetings, recordings) and comment tables;
   remove tokens and connector credentials that UAT must not use.
3. Dump the masked database and restore it into UAT; restore ArangoDB and Qdrant from the same prod backup set.
4. Re-point UAT connections at UAT sources and re-sync their catalogs.

> **Be aware:** encrypted values (MFA secrets, connector tokens, connection credentials) are protected with ASP.NET
> Data Protection under the application name `DP_APP_NAME`. A UAT copy can only read them if it uses the same
> `DP_APP_NAME`, which means UAT can read production credentials. Prefer deleting or replacing those values during
> masking over sharing the name.

## Prod

Prod runs only tags that passed UAT, has its own cloud boundary (subscription, account or project), its own DNS name,
its own secrets, and is never torn down. The single-VM kit is a starting point (the kit's own README says it is "not
for production as is": one VM, no high availability, data on the VM disk, passwords in a file). Plan the move to the
target architecture on each cloud page under **Production hardening (recommended)**, and until then apply the
[security](operations.md#security) and [backup](operations.md#backups) practices in Operations.

Before the first prod `up`, decide what data it starts with: `up` always copies a data snapshot (see
[Known limitations](#known-limitations-of-the-kit-for-multiple-environments)).

## How settings are generated: `make-env.sh`

Every kit command that deploys runs `scripts/make-env.sh <cloud> <public-ip>`. It writes the environment's settings
into `deploy/.out/<cloud>/` (directories mode 700, files mode 600) and **reuses values it generated before**, because
the databases keep the password they were created with.

`deploy/.out/<cloud>/.env` — variables used by `compose.yml`:

| Variable | Source |
|---|---|
| `DOMAIN` | `<cloud>.<ROOT_DOMAIN>` |
| `MAIL_DOMAIN` | `collabiq.<DOMAIN>` |
| `PUBLIC_IP` | The VM's public IP (Jitsi advertises it) |
| `BOOTSTRAP_SUPERADMIN_EMAIL` | Read from `local-dev/run-backend.sh`: first sign-in with this email becomes Superadmin |
| `POSTGRES_PASSWORD`, `ARANGO_ROOT_PASSWORD`, `QDRANT_API_KEY`, `AIRFLOW_ADMIN_PASSWORD`, `TOOLS_PASSWORD` | Generated once (random), then kept |
| `JWT_SIGNING_KEY` | Generated once per environment (48 random bytes); production refuses development keys |
| `DP_APP_NAME` | The Data Protection application name of the local development backend, so copied encrypted data stays readable |
| `TOOLS_USER` | `valuepulse` |
| `ANTHROPIC_API_KEY`, `OPENAI_API_KEY` | Copied from `local-dev/.env.anthropic` and `local-dev/.env.openai` (warns if missing) |
| `MAIL_PASSWORD_SYSTEM`, `MAIL_MASTER_PASSWORD`, `CALDAV_PASSWORD` | Copied from `local-dev/collab/.env` (must match the copied mail and calendar accounts) |
| `JICOFO_AUTH_PASSWORD`, `JVB_AUTH_PASSWORD`, `JIGASI_XMPP_PASSWORD`, `JIBRI_RECORDER_PASSWORD`, `JIBRI_XMPP_PASSWORD` | Generated once, then kept |
| `SRC_PG_*`, `SRC_MYSQL_*`, `SRC_MSSQL_*`, `SRC_ORACLE_*` | Copied from `~/local-databases/.env` (sample source databases) |

On the VM, `setup.sh` adds `TOOLS_PASSWORD_HASH` (a bcrypt hash of `TOOLS_PASSWORD` for Caddy).

`deploy/.out/<cloud>/secrets/appsettings.Production.json` — a copy of the backend's `appsettings.json` from the
workspace (AI providers, OAuth sign-in, storage, signing settings). It is mounted read-only into the API container and
is never baked into an image.

Nothing is printed: the script ends with "Settings for `<domain>` in deploy/.out/`<cloud>` (passwords not shown)".

### Variables that select the target

These are read from your shell by the scripts; none are stored.

| Variable | Default | Used by |
|---|---|---|
| `ROOT_DOMAIN` | the vendor's domain — **always set it** | All: `DOMAIN = <cloud>.<ROOT_DOMAIN>`, DNS records |
| `REPO` | `~/Documents/valuepulse.ai-repo` | Local clone whose `HEAD` is deployed |
| `REPO_URL` | the vendor's GitHub repository — set it to your fork | URL the VM clones |
| `REPO_KEY` | `~/.ssh/valuepulse_repo_ro` | Read-only deploy key copied to the VM |
| `SSH_KEY` | `~/.ssh/valuepulse_deploy` (created if missing) | SSH to the VM |
| `VM_USER` | `vpadmin` | VM admin user |
| `DOCKER_HOST` | Colima socket on macOS | Local Docker for the data snapshots |
| `LOCAL_DATABASES` | `~/local-databases` | Sample database credentials and extras |
| `REFRESH_DATA` | `0` | `1` forces a new local snapshot |
| Azure: `AZ_LOCATION`, `AZ_RG`, `AZ_VM`, `AZ_SIZE` | `eastus2`, `rg-valuepulse-test`, `vp-azure-test`, `Standard_E4s_v6` | [azure.sh](azure.md) |
| AWS: `AWS_REGION`, `AWS_TYPE` | `us-east-1`, `r6i.xlarge` | [aws.sh](aws.md) |
| Google Cloud: `GCP_PROJECT`, `GCP_REGION`, `GCP_ZONE`, `GCP_TYPE` | a vendor project — **always set `GCP_PROJECT`**, `us-central1`, `us-central1-a`, `n2-highmem-4` | [gcp.sh](gcp.md) |

## Keeping three settings sets

The kit has **no environment name parameter**. Three things are fixed per cloud: the settings folder
`deploy/.out/` (with `<cloud>/` inside), the DNS name `<cloud>.<ROOT_DOMAIN>`, and — on AWS and Google Cloud — the
resource names (`vp-aws-test`, `vp-gcp-test`). To run dev, UAT and prod side by side today, separate them on all three
axes:

1. **A cloud boundary per environment.** Use a separate Azure subscription (or at least `AZ_RG` + `AZ_VM`), AWS
   account (or region, via `AWS_REGION`, since lookups are regional), and Google Cloud project (`GCP_PROJECT`).
   Separate accounts are also what you want for access control and billing.
2. **A DNS name per environment** through `ROOT_DOMAIN`, for example:

   | Environment | `ROOT_DOMAIN` | App address (Azure) |
   |---|---|---|
   | Dev | `dev.example.com` | `https://azure.dev.example.com` |
   | UAT | `uat.example.com` | `https://azure.uat.example.com` |
   | Prod | `example.com` | `https://azure.example.com` |

3. **A settings folder per environment**, kept outside any git working copy and selected with a symlink before each
   command, because the kit always reads `deploy/.out`:

   ```bash
   # once
   mkdir -p ~/valuepulse-envs/{dev,uat,prod} && chmod 700 ~/valuepulse-envs ~/valuepulse-envs/*
   # if deploy/.out is still a real folder, move its contents into the environment it belongs to and remove it,
   # otherwise ln would create the link inside it
   #   mv deploy/.out/* deploy/.out/.[!.]* ~/valuepulse-envs/dev/ 2>/dev/null; rmdir deploy/.out

   # each time, for example UAT on Azure
   ln -sfn ~/valuepulse-envs/uat deploy/.out
   export ROOT_DOMAIN=uat.example.com AZ_RG=rg-valuepulse-uat AZ_VM=vp-azure-uat
   az account set --subscription "<uat subscription>"
   deploy/scripts/azure.sh redeploy
   ```

   A small wrapper script per environment that sets these variables avoids deploying to the wrong place. Do not keep
   the folders inside the repository: only `deploy/.out/` is git-ignored.

Treat each folder as that environment's secret store and back it up securely: if you lose `.env`, a redeploy
generates new passwords that no longer match the databases on the VM. See [Secrets](secrets.md).

## Known limitations of the kit for multiple environments

These come from how the scripts behave today. They do not block a dev or demo environment, but plan around them for
UAT and prod.

- **`up` always ships data.** `up` uploads `deploy/.out/data/` and, if it is empty, takes a new snapshot of the local
  development databases. On a VM's first install `setup.sh` restores it. For a prod that should start empty, there is
  no kit option; the VM bootstraps an empty schema only when no `postgres.dump` reaches it.
- **Settings come from the workstation's local dev setup.** AI keys, CollabIQ passwords, the superadmin email,
  `appsettings.Production.json` and `DP_APP_NAME` are taken from the local development workspace. Review
  `appsettings.Production.json` per environment before deploying (prod must not carry dev credentials).
- **Sample databases are always built** on first install (≈30–45 minutes, mostly Oracle). They are only for demos.
- **The workstation needs the full development workspace:** the backend (for `dotnet ef migrations script`), the
  CollabIQ configuration, WorkIQ editor bundles, the .NET SDK with `dotnet-ef`, Docker (for snapshots), `python3`,
  `git`, `ssh`, `curl` and `dig`.

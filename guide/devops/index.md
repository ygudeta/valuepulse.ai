---
title: DevOps guide
description: How valuepulse is built, deployed and operated in your own Azure, AWS or Google Cloud account, with dev, UAT and prod environments.
---
This guide is for the operator who installs and runs valuepulse in their company's own cloud. It covers the
architecture, the three-environment model (dev, UAT, prod), the deployment kit for each cloud, releases, secrets and
day-to-day operations.

| Page | What it covers |
|---|---|
| [Environments](environments.md) | Local dev, shared cloud dev, UAT and prod: purpose, data, access, sizing, cost, one settings set per environment |
| [Azure](azure.md) | `scripts/azure.sh`: prerequisites, commands, what it creates, cost, teardown, troubleshooting |
| [AWS](aws.md) | `scripts/aws.sh`: the same for EC2 |
| [Google Cloud](gcp.md) | `scripts/gcp.sh`: the same for Compute Engine |
| [Releases](releases.md) | Promoting code dev → UAT → prod, smoke checks, rollback, promoting dashboards and products with `vpctl` |
| [Secrets](secrets.md) | Every secret by name and category, where it lives, rotation |
| [Operations](operations.md) | Backups, logs, health, upgrades, scaling, security, incident checklist, cost control |
| [Sleep and wake a demo VM](demo-vm-sleep.md) | Deallocate an idle demo VM on its own and start it again from a wake link |
| [Databricks Free Edition](databricks-free-edition.md) | What works on a Free Edition workspace, what doesn't, copying tables between workspaces |

> **What exists today and what is guidance.** The deployment kit in `deploy/` (see `deploy/README.md` in the repository) creates
> **one virtual machine per environment that runs everything in Docker Compose**. Everything this guide describes as a
> command is in that kit. Sections titled **"Production hardening (recommended)"** describe a target architecture
> (managed containers, managed Postgres, image registries, CI/CD with approvals). The kit does **not** do those
> things today; treat them as a plan, not as features.

## Architecture

One Ubuntu 24.04 VM (4 vCPU, 32 GB RAM, 128 GB disk) runs the whole platform as a Docker Compose project named
`valuepulse` (`deploy/compose.yml`). Only Caddy and the mail and video ports are reachable from the internet;
every other service is on the Compose network and reached by container name.

```text
                    Internet
                       │
     80/443 TCP        │ 25 TCP (incoming mail)      10000 UDP (video)
        ┌──────────────┼─────────────────────────────┐
        ▼              ▼                             ▼
  ┌───────────┐  ┌──────────────┐              ┌────────────┐
  │  Caddy    │  │ collab-mail  │              │ jitsi-jvb  │
  │  (web)    │  └──────────────┘              └────────────┘
  │ SPA + TLS │
  └─────┬─────┘
        │ /api/*  (prefix stripped), /signin-*, /signout-*, /.well-known/*, /oauth/*, /mcp, /openapi/*, /hangfire
        ▼
  ┌───────────┐───► Postgres (valuepulse, valuepulse_jobs)
  │   API     │───► ArangoDB (catalog graph)      ───► Qdrant (search index)
  │ (.NET 9)  │───► SQLGlot   ───► DecisionIQ    ───► Gotenberg (PDF)
  └───────────┘───► Airflow   ───► CollabIQ mail / CalDAV
                    Trino and Spark (composable engines, registered at run time)
                    Anthropic and OpenAI APIs (outbound HTTPS)
```

### Components

| Compose service | Container | Image / build | Internal port | Role |
|---|---|---|---|---|
| `web` | `vp-web` | built: `deploy/docker/web.Dockerfile` (Vite build served by Caddy 2.8.4) | 80, 443 (published) | Single-page app, automatic HTTPS (Let's Encrypt), reverse proxy to the API and consoles |
| `api` | `vp-api` | built: `deploy/docker/api.Dockerfile` (.NET 9) | 8080 | The valuepulse API; health at `/health` |
| `postgres` | `vp-postgres` | `postgres:17-bookworm` | 5432 | Application database `valuepulse` and job database `valuepulse_jobs` (Hangfire) |
| `arangodb` | `vp-arangodb` | `arangodb:3.12.4` | 8529 | Metadata catalog and graphs (database `ValuePulse`) |
| `qdrant` | `vp-qdrant` | `qdrant/qdrant:v1.14.1` | 6333 | Vector search index (`metadata_collection`) |
| `sqlglot` | `vp-sqlglot` | built: `deploy/docker/sqlglot.Dockerfile` | 8000 | SQL parsing and dialect translation |
| `decisioniq` | `vp-decisioniq` | built from `backend/decisioniq_api` | 8001 | Optimisation solver and DuckDB engine relay |
| `gotenberg` | `vp-gotenberg` | `gotenberg/gotenberg:8` | 3000 | Renders dashboards and documents to PDF |
| `trino` | `vp-trino` | built: `deploy/docker/trino` (Trino 484) | 8080 | Composable engine; Iceberg REST catalogs registered at run time |
| `spark` | `vp-spark` | built: `deploy/docker/spark` (Spark 4.0.1 + Iceberg) | 15002 (Connect), 4040 (UI) | Composable engine (Spark Connect) |
| `airflow` | `vp-airflow` | `apache/airflow:2.10.5-python3.11` (standalone) | 8080 | Pipelines |
| `collab-mail` | `vp-collab-mail` | `docker-mailserver 14.0.0` | 25 (published), 587, 143 | CollabIQ mail (SMTP/IMAP) |
| `collab-webmail` | `vp-collab-webmail` | `roundcube 1.6.9` | 80 | CollabIQ webmail |
| `collab-calendar` | `vp-collab-calendar` | `docker-radicale 3.2.3.0` | 5232 | CollabIQ calendars (CalDAV) |
| `jitsi-web`, `jitsi-prosody`, `jitsi-jicofo`, `jitsi-jvb` | `vp-collab-jitsi-*` | `jitsi/*:stable-9823` | 80; UDP 10000 (published) | CollabIQ video meetings |
| `db-postgres`, `db-mysql`, `db-sqlserver`, `db-oracle` | `local-*` | Postgres 16, MySQL 8.4, SQL Server 2022 Developer, Oracle Free | 127.0.0.1 only: 5434, 3307, 1433, 1521 | **Sample source databases** for demos and tests (BIRD dev set, DecisionIQ samples). Not needed in production. |

Containers keep the same names as in local development, so endpoints stored in the data (for example
`sc://vp-spark:15002`, `http://vp-decisioniq:8001`) work unchanged after a copy.

### Public addresses

Each environment has one base name, `DOMAIN`, which the kit builds as `<cloud>.<ROOT_DOMAIN>` (for example
`azure.example.com`). Caddy serves:

| Address | What | Protection |
|---|---|---|
| `https://<cloud>.example.com` | The app; `/api/*` and sign-in, OAuth, MCP, OpenAPI and Hangfire paths go to the API | App sign-in (Hangfire has its own basic auth) |
| `https://meet.<cloud>.example.com` | CollabIQ video (Jitsi) | Jitsi |
| `https://mail.<cloud>.example.com` | CollabIQ webmail (Roundcube) | Mail account sign-in |
| `https://trino.<cloud>.example.com`, `https://spark.<cloud>.example.com` | Engine consoles | Caddy basic auth: user `TOOLS_USER`, password `TOOLS_PASSWORD` |
| `https://airflow.<cloud>.example.com` | Airflow UI | Airflow's own sign-in (user `airflow`, `AIRFLOW_ADMIN_PASSWORD`) |
| `firstname.lastname@collabiq.<cloud>.example.com` | CollabIQ mail addresses (MX → `mail.<cloud>…`) | — |

Caddy also sets HSTS, `X-Content-Type-Options: nosniff` and `Referrer-Policy`, and caches `/assets/*` for a year.

### Open ports

| Port | Why |
|---|---|
| TCP 80, 443 | Web app and consoles (80 is needed for Let's Encrypt and redirects) |
| TCP 25 | Incoming mail for the environment's CollabIQ mail domain |
| UDP 10000 | Jitsi video bridge |
| TCP 22 | SSH, **only from the public IP of the computer that created the VM** (captured once at creation) |

Outbound: the VM reaches GitHub (to fetch the code), container registries, package mirrors, Let's Encrypt, the AI
providers, and — when sample databases are loaded — the BIRD dataset download.

## How a deployment works

The kit runs on an operator workstation (macOS or Linux with bash). For each command it:

1. Generates or reuses the environment's settings in `deploy/.out/<cloud>/` (`scripts/make-env.sh`).
2. Records the git commit to deploy (`scripts/bundle.sh`): the **last commit of the local repository clone, which must
   already be pushed**, plus a small `extras.tar.gz` (idempotent database migrations SQL, CollabIQ configuration,
   WorkIQ editor bundles).
3. Copies settings and extras to the VM over SSH. The VM fetches the code from GitHub itself using a read-only deploy
   key, so the source is never uploaded from the workstation.
4. Runs `deploy/remote/setup.sh` on the VM as root: installs Docker, adds 8 GB swap, builds every image **on the VM**,
   restores data on first install, applies migrations, starts everything and waits for the API health check.

There is no image registry: images are built on each VM from the same commit. See
[Releases](releases.md#production-hardening-recommended) for the recommended build-once model.

## Three environments

| | Dev | UAT | Prod |
|---|---|---|---|
| Purpose | Build and try features | Release candidate testing and sign-off | Business use |
| Where | Local Docker on a laptop, plus an optional shared cloud dev VM | Its own VM (ideally its own subscription / account / project) | Its own VM (its own subscription / account / project) |
| Data | Synthetic and sample databases | Masked copy of prod (manual procedure) | Real |
| Code | Any commit | A release tag | The same tag, after UAT sign-off |
| Up time | Office hours; tear down when idle | During test cycles | Always on |

Details: [Environments](environments.md).

## Cloud service mapping

What each component uses today, and what the recommended managed target is (see each cloud page's
"Production hardening (recommended)" section; nothing in the right-hand columns is created by the kit).

| Component | Today (all clouds) | Azure target | AWS target | Google Cloud target |
|---|---|---|---|---|
| Compute | One VM with Docker Compose | Azure Container Apps | ECS on Fargate | Cloud Run |
| Images | Built on the VM | Azure Container Registry | ECR | Artifact Registry |
| Edge / TLS | Caddy + Let's Encrypt | Container Apps ingress or Front Door / Application Gateway | Application Load Balancer + ACM | External HTTPS Load Balancer + managed certificates |
| Postgres | Container + Docker volume | Azure Database for PostgreSQL Flexible Server | RDS for PostgreSQL | Cloud SQL for PostgreSQL |
| ArangoDB, Qdrant | Containers + volumes | Containers with persistent storage (or vendor-managed services) | Same | Same |
| Secrets | `.env` and `appsettings.Production.json` files on the VM | Key Vault | Secrets Manager | Secret Manager |
| DNS | `scripts/dns.sh` (GoDaddy API or manual records) | Azure DNS | Route 53 | Cloud DNS |
| Backups | Manual (see [Operations](operations.md)) | Flexible Server backups, disk snapshots | RDS snapshots, EBS snapshots | Cloud SQL backups, disk snapshots |
| Logs | `docker compose logs` on the VM | Log Analytics | CloudWatch Logs | Cloud Logging |
| Network | Public IP + cloud firewall | VNet, private endpoints | VPC, private subnets, security groups | VPC, Serverless VPC access, firewall rules |

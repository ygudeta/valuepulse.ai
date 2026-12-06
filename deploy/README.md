# Running ValuePulse in Docker

Everything here runs from one Compose file, `compose.yml`, driven by `setup.sh` (also at the repository root):

- **On your computer:** `./setup.sh` — the app on `http://localhost:8080`. See the
  [Quickstart](../README.md#quickstart-docker) in the main README.
- **On a server with a domain:** `./setup.sh --domain valuepulse.example.com` — HTTPS with Let's Encrypt.
- **On a new Azure, AWS or Google Cloud VM:** `scripts/<cloud>.sh up` creates the VM and runs the above on it.

## setup.sh

```
./setup.sh [options]        generate settings (first run), build, migrate, start; run again to update
  --email ADDRESS           administrator: its first sign-in becomes Superadmin
  --with LIST               optional parts: engines, airflow, collab, or all
  --with-samples            sample source databases (BIRD dev set + DecisionIQ samples), then seed/seed.sh
  --sample-engines LIST     which sample engines (default postgres,mysql,sqlserver,oracle)
  --domain NAME             server mode: HTTPS on 80/443 for NAME (and meet./mail./trino./spark./airflow.NAME)
  --port N                  local mode: the app's port on 127.0.0.1 (default 8080)
  --project NAME            Compose project name (default valuepulse), to run two installs on one Docker host
./setup.sh signin-link      the administrator's sign-in link
./setup.sh samples | seed   load the sample databases (then the seed) | run seed/seed.sh again
./setup.sh status | logs [service] | stop | down [--volumes]
```

What it does: writes `deploy/.env` (generated passwords and keys, kept across runs) and `deploy/api.env` (this install's
application settings), builds the images, starts PostgreSQL, ArangoDB (and creates its collections and graphs from
`remote/arango-schema.json`) and Qdrant, applies the database migrations (the `migrate` service: EF Core migrations as an
idempotent SQL script), then starts the rest and waits for the API. Both files are mode 600 and git-ignored.

| Part | Services | How to turn on |
| --- | --- | --- |
| core | web (Caddy + the app), api, postgres, arangodb, qdrant, sqlglot, decisioniq (DuckDB/HiGHS), gotenberg | always |
| engines | Trino, Spark (Spark Connect) for Iceberg REST catalogs; register them in the app as `http://vp-trino:8080` and `sc://vp-spark:15002` | `--with engines` |
| airflow | Apache Airflow (pipelines) | `--with airflow` |
| collab | CollabIQ: mail (docker-mailserver), webmail (Roundcube), calendar (Radicale), video (Jitsi) | `--with collab` |
| samples | PostgreSQL, MySQL, SQL Server, Oracle with the BIRD dev set and DecisionIQ samples | `--with-samples` |

**Sample data in a cloud warehouse.** `seed/warehouses/seed-warehouse.sh snowflake|databricks|bigquery` puts BIRD
samples into Iceberg tables in your own warehouse and adds the matching data products; the engines above then read them
through the warehouse's Iceberg catalog. Run it with `--check` first. The privileges and external-access settings it
needs are in [Iceberg on Snowflake, Databricks and BigQuery: permissions and external access](../guide/data-products/iceberg-warehouse-permissions.md)
and [seed/README.md](../seed/README.md#warehouses-optional).

Inside the Compose network services keep fixed names (`vp-api`, `vp-postgres`, `local-mysql` …), so endpoints stored in
the data work in every install. A connection to a sample database uses the host `local-postgres` (port 5432),
`local-mysql` (3306), `local-sqlserver` (1433) or `local-oracle` (1521, service `FREEPDB1`), user `appuser`, and the
passwords `SRC_*` in `deploy/.env`.

**Sign-in.** Without an identity provider, `./setup.sh signin-link` prints a private link that signs in the
administrator email (a long random token in `deploy/.env`; anyone with the link can sign in as the administrator, so
keep it private). To let other people sign in, add Google, Microsoft or GitHub: create an OAuth client with the redirect
URI `<app URL>/signin-google` (or `/signin-microsoft`, `/signin-github`), then run
`GOOGLE_CLIENT_ID=… GOOGLE_CLIENT_SECRET=… ./setup.sh` (or `MICROSOFT_…`, `GITHUB_…`). On the first Google sign-in the
administrator email also becomes Superadmin.

**Samples and the seed hook.** `--with-samples` starts the sample engines, downloads the BIRD dev set
(<https://bird-bench.github.io/>, `dev.zip`, ~330 MB, checksum-checked) inside a loader container, loads its 11
databases into each engine (`samples/load_bird.py`; with Oracle 20–40 min), seeds the DecisionIQ samples
(`samples/seed_decisioniq.py`), then runs `seed/seed.sh` from the repository root when it exists. The hook gets
`VP_APP_URL`, `VP_API_URL`, `VP_SIGNIN_URL`, `VP_ADMIN_EMAIL`, `VP_DEPLOY_DIR`, `VP_COMPOSE_PROJECT`, `VP_NETWORK` and
`VP_SAMPLE_ENGINES`, plus everything in `deploy/.env`. SQL Server and Oracle need about 6 GB of memory between them;
`--sample-engines postgres,mysql` keeps it small.

**WorkIQ editors.** The document, spreadsheet, presentation and PDF editors (WordCraft, GridCraft, DeckCraft, PdfCraft;
MIT or Apache-2.0) are built bundles too big for git. `setup.sh` downloads them once from the
[workiq-editors-v1 release](https://github.com/ygudeta/valuepulse.ai/releases/tag/workiq-editors-v1) (about 70 MB,
checksum-checked) into `frontend/public/workiq/` before building. `WORKIQ_EDITORS_URL` points at another copy;
`WORKIQ_EDITORS_URL=none` skips them (WorkIQ then can't open documents, sheets or decks).

## Cloud VMs (Azure, AWS, Google Cloud)

One Ubuntu 24.04 VM (4 vCPU, 32 GB) runs everything in Docker:

| Cloud | Script | Size | About |
| --- | --- | --- | --- |
| Azure | `scripts/azure.sh` | Standard_E4s_v6 | $0.25/h |
| AWS | `scripts/aws.sh` | r6i.xlarge | $0.25/h |
| Google Cloud | `scripts/gcp.sh` | n2-highmem-4 | $0.26/h |

Remove it when done: `scripts/<cloud>.sh down`.

```bash
az login                                 # or: aws login, gcloud auth login (+ GCP_PROJECT)
export DOMAIN=valuepulse.example.com ADMIN_EMAIL=you@example.com
export ANTHROPIC_API_KEY=… OPENAI_API_KEY=…
scripts/azure.sh up                      # VM, DNS records to add, build from the repository, start (~30 min)
scripts/azure.sh signin-link             # the administrator's sign-in link
```

```
scripts/<cloud>.sh up          create the VM (or reuse it), DNS, build, start
scripts/<cloud>.sh redeploy    new code, data kept (setup.sh again on the VM)
scripts/<cloud>.sh databases   load the sample databases and run the seed hook
scripts/<cloud>.sh signin-link | status | ssh | logs [service]
scripts/<cloud>.sh down        delete the VM, disk, IP and firewall
DRY_RUN=1 scripts/<cloud>.sh up   show what would be created, uploaded and run; change nothing
```

Settings (environment variables, or `deploy/.out/cloud.env` on your computer):

| Variable | |
| --- | --- |
| `DOMAIN` | the app's host name; or `ROOT_DOMAIN`, then each cloud gets `<cloud>.ROOT_DOMAIN` |
| `ADMIN_EMAIL` | its first sign-in becomes Superadmin |
| `ANTHROPIC_API_KEY`, `OPENAI_API_KEY` | AI keys (see the main README for what needs which) |
| `WITH` | optional parts (default `all`); `WITH_SAMPLES=1` also loads the sample databases |
| `REPO_URL`, `REPO_REF` | what the VM builds: default the public repository over HTTPS, at this checkout's commit (push it first) |
| `REPO_KEY` | a read-only deploy key, only for a private repository over SSH |
| `GOOGLE_CLIENT_ID` … | identity providers, as for setup.sh |
| `AZ_*`, `AWS_*`, `GCP_*` | region, size and names (see each script) |

The VM fetches the code itself, so only a small settings file (`deploy/.out/<cloud>/install.env`, mode 600) is uploaded.
On the VM the checkout is `/opt/valuepulse/app` and its generated settings `/opt/valuepulse/app/deploy/.env`.

**DNS.** `scripts/dns.sh` prints the records to add at any DNS provider and waits until they resolve: `A <domain>`,
`A meet|mail|trino|spark|airflow.<domain>` (or one wildcard), and `MX collabiq.<domain> → mail.<domain>` for CollabIQ
mail. With a GoDaddy API key (`GODADDY_KEY`, `GODADDY_SECRET`, and `ROOT_DOMAIN` set to the GoDaddy domain) it adds them
itself. HTTPS starts once the names resolve.

**What's open.** 80/443 (Caddy: the app, `/api` and the sign-in callbacks go to the API), 25 (incoming CollabIQ mail) and
UDP 10000 (video); SSH only from the computer that created the VM.

| Address | What |
| --- | --- |
| `https://<domain>` | the app |
| `https://meet.<domain>` / `https://mail.<domain>` | CollabIQ video / webmail |
| `https://trino.<domain>` / `https://spark.<domain>` | engine consoles (user `valuepulse`, `TOOLS_PASSWORD` in the VM's `deploy/.env`) |
| `https://airflow.<domain>` | Airflow (user `airflow`, `AIRFLOW_ADMIN_PASSWORD`) |

**CollabIQ mail.** Addresses are `firstname.lastname@collabiq.<domain>`, one mail domain per environment with its own MX
record. Sending to outside addresses is not enabled (it needs SPF/DKIM and a relay; clouds block outgoing port 25).

### Maintainers: a copy of local development data (`DATA=snapshot`)

The project's own test environments run with a copy of a development workspace's data instead of empty databases. With
`DATA=snapshot` (and the development workspace layout: `ValuePulse.Backend-master/` next to `deploy/`), `up` also:
`scripts/make-env.sh` (settings in `.out/<cloud>/`, the workspace's application settings as `appsettings.Production.json`),
`scripts/snapshot.sh` (local Postgres, ArangoDB and Qdrant data in `.out/data/`), `scripts/snapshot-extras.sh` (objects
the sample databases gained), and `scripts/bundle.sh` (migrations SQL, CollabIQ configuration, WorkIQ editor bundles).
`remote/setup.sh --commit` restores the data on first install; `scripts/<cloud>.sh fresh-data` replaces it with a new
snapshot. Data (including connection credentials) is copied to the VM.

## Files

- `compose.yml` (+ `compose.local.yml`, `compose.local-collab.yml` / `compose.domain.yml`), `Caddyfile` (domain) /
  `Caddyfile.local`, `docker/`:
  what runs and how it's built
- `setup.sh`: settings, build, migrations, start; `collab-template/`: CollabIQ configuration it fills in
- `samples/`: the sample-database loader (`load_samples.py` in a container; `load_bird.py`, `seed_decisioniq.py`)
- `scripts/`: cloud VMs (`azure.sh`, `aws.sh`, `gcp.sh`, `lib-cloud.sh`, `common.sh`), DNS (`dns.sh`), snapshot flow
- `remote/setup.sh`: runs on the VM (Docker, swap, then `setup.sh --domain`, or the snapshot restore)

`.env`, `api.env`, `secrets/`, `collab/` and `.out/` hold generated settings and data and are never committed.

## Not for production as is

One VM or computer, no high availability, data on its disk, passwords in a file on it. Back up the Docker volumes
(`docker volume ls | grep <project>`) if the data matters.

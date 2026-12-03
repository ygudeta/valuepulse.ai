# ValuePulse test environments (Azure, AWS, GCP)

One Ubuntu 24.04 VM per cloud (4 vCPU, 32 GB) runs everything in Docker, with a copy of local development's data:

| Cloud | App | Script | Size |
|---|---|---|---|
| Azure | https://azure.valuepulse.ai | `scripts/azure.sh` | Standard_E4s_v6 |
| AWS | https://aws.valuepulse.ai | `scripts/aws.sh` | r6i.xlarge |
| GCP | https://gcp.valuepulse.ai | `scripts/gcp.sh` | n2-highmem-4 |

Each costs about **$0.25–0.30/hour** while it exists. Remove it when done: `scripts/<cloud>.sh down`.

## Commands

```
scripts/<cloud>.sh up          # create the VM (or reuse it), DNS, copy code + data, build, start (~30 min first time)
scripts/<cloud>.sh redeploy    # new code only, data kept
scripts/<cloud>.sh fresh-data  # replace the VM's data with a new snapshot of local development
scripts/<cloud>.sh databases   # (re)build the sample source databases (BIRD dev set, DecisionIQ samples) on a running VM
scripts/<cloud>.sh status | ssh | logs [service]
scripts/<cloud>.sh down        # delete the VM, disk, IP, firewall and DNS records
```

Sign in to the cloud CLI first (`az login`, `aws login`, `gcloud auth login`). Images are built **from the git
repository's last commit**, which must be pushed: the VM fetches it from GitHub itself with a read-only deploy key
(`~/.ssh/valuepulse_repo_ro`, registered on the repository as "ValuePulse cloud test VMs (read-only)"), so only
settings and a ~60 KB extras file are uploaded from this computer.

## What runs

Caddy (the web app, automatic HTTPS; `/api` and the sign-in / MCP / OAuth paths go to the API), the API, Postgres,
ArangoDB, Qdrant, SQLGlot, DecisionIQ (DuckDB), Gotenberg, Trino, Spark (Spark Connect), Airflow, and CollabIQ (mail,
webmail, calendar, Jitsi video). Only 80/443, 25 (incoming mail) and UDP 10000 (video) are open; SSH only from the
computer that created the VM.

| Address | What |
|---|---|
| `https://<cloud>.valuepulse.ai` | the app |
| `https://meet.<cloud>…` / `https://mail.<cloud>…` | CollabIQ video / webmail |
| `https://trino.<cloud>…` / `https://spark.<cloud>…` | engine consoles (user `valuepulse`, `TOOLS_PASSWORD` in `.out/<cloud>/.env`) |
| `https://airflow.<cloud>…` | Airflow (user `airflow`, `AIRFLOW_ADMIN_PASSWORD`) |

## DNS (GoDaddy)

`scripts/dns.sh` creates `A <cloud>`, `A meet|mail|trino|spark|airflow.<cloud>` and `MX collabiq.<cloud> → mail.<cloud>`.
With a GoDaddy API key in `local-dev/secrets/godaddy.env` (`GODADDY_KEY=…`, `GODADDY_SECRET=…`, from
https://developer.godaddy.com/keys, Production) it does this itself; otherwise (or when GoDaddy refuses API access,
which it does for accounts with fewer than 10 domains) it prints the records to add by hand and waits until they
resolve. GoDaddy doesn't accept wildcards such as `*.azure`.

## Sample source databases

The laptop's connections to `~/local-databases` (PostgreSQL, MySQL, SQL Server, Oracle on 127.0.0.1) work in the cloud
too. Each VM runs `local-postgres`, `local-mysql`, `local-sqlserver` and `local-oracle` (the laptop's names and ports,
bound to the VM's 127.0.0.1 only, with the same users and passwords) and builds them from the source, like the laptop:
`remote/load-sample-dbs.sh` downloads the BIRD dev set (https://bird-bench.github.io/, `dev.zip`, checksum-checked) and
runs `samples/load_bird.py` (11 databases into all four engines) and `samples/seed_decisioniq.py` (DecisionIQ samples,
fixed seed). Nothing large is uploaded from the laptop. The copied connections are pointed at the containers
(`remote/connections-to-vm.sql`). First install loads them automatically (~30–45 min, mostly Oracle);
`scripts/<cloud>.sh databases` rebuilds them.

## CollabIQ mail

Addresses are `firstname.lastname@collabiq.<cloud>.valuepulse.ai` — one mail domain per environment, with its own MX
record, so mail from outside reaches the environment it was addressed to. Mailboxes copied from development
(`@collab.local`) are renamed on restore. Sending to outside addresses is not enabled (needs SPF/DKIM and a relay;
clouds block outgoing port 25).

## Sign-in

Google and Microsoft only return to registered addresses. Per environment add:
- Google OAuth client → authorized origin `https://<cloud>.valuepulse.ai`, redirect URI `https://<cloud>.valuepulse.ai/signin-google`
- Microsoft app registration → Web redirect URI `https://<cloud>.valuepulse.ai/signin-microsoft`

## Files

- `compose.yml`, `Caddyfile`, `docker/` — what runs and how it's built
- `scripts/make-env.sh` — per-cloud settings in `.out/<cloud>/` (generated passwords, kept across redeploys; the local
  application settings as `appsettings.Production.json`; a per-environment token signing key)
- `scripts/snapshot.sh` — local Postgres, ArangoDB and Qdrant data in `.out/data/`
- `scripts/bundle.sh` — the commit to deploy + `extras.tar.gz` (idempotent migrations SQL, CollabIQ configuration)
- `remote/setup.sh` — runs on the VM: Docker, swap, build, restore data (first install), migrations, start

`.out/` holds secrets and data and is never committed.

## Not for production as is

One VM, no high availability, data on the VM disk, test passwords in a file. Data from local development (including
connection credentials) is copied to the VM. Connections to databases on the developer's laptop work only for the sample databases copied above.

---
title: Operations
description: Backups and restore, logs, health monitoring, upgrades, scaling, security, an incident checklist and cost control for a valuepulse environment.
---
Commands below run either on the workstation (`scripts/<cloud>.sh …`) or on the VM after `scripts/<cloud>.sh ssh`,
in `/opt/valuepulse/deploy` with `sudo`. Where a step is not part of the kit, it says so.

## What holds state

| Data | Where on the VM | Backed up by the kit? |
|---|---|---|
| Application database `valuepulse` (users, products, dashboards, settings, Data Protection keys) | Docker volume `pg-data` (`vp-postgres`) | No |
| Job database `valuepulse_jobs` (Hangfire) | Same volume | No (re-creatable) |
| Catalog graph (`ValuePulse` database) | Volumes `arango-data`, `arango-apps` (`vp-arangodb`) | No |
| Search index `metadata_collection` | Volumes `qdrant-data`, `qdrant-snapshots` (`vp-qdrant`) | No |
| Trino catalogs registered at run time | Volume `trino-catalogs` | No |
| Airflow metadata and DAGs | Volume `airflow-home` | No |
| CollabIQ mail | Volumes `mail-data`, `mail-state` | No |
| CollabIQ calendars and mail accounts | Folders `/opt/valuepulse/deploy/collab/radicale-data` and `collab/mail-config` | No — and see the warning below |
| TLS certificates | Volume `caddy-data` | Not needed (re-issued) |
| Settings | `/opt/valuepulse/deploy/.env`, `secrets/` | Source of truth is the workstation settings folder |

> **Warning:** every `redeploy` deletes `/opt/valuepulse/deploy` and unpacks it again from the commit and the extras
> bundle, which includes the CollabIQ calendar data and mail account files **from the workstation**. Calendar changes
> and mailboxes created on the VM since the last deploy are overwritten. Back up `collab/` before a redeploy if
> CollabIQ calendars are in use.

`scripts/snapshot.sh` backs up **local development**, not a VM. There is no VM backup script in the kit.

## Backups

Take backups before every prod release, and on a schedule (for example nightly via cron on the VM, copied off the VM
to object storage). Two complementary methods:

### Disk snapshots (whole VM, simplest)

Stop the stateful containers for a consistent snapshot, snapshot the OS disk with the cloud CLI, start them again.
Not part of the kit; examples:

```bash
# on the VM
cd /opt/valuepulse/deploy && sudo docker compose stop api postgres arangodb qdrant
# on the workstation (one of)
az snapshot create -g "$AZ_RG" -n vp-$(date +%Y%m%d) --source "$(az vm show -g "$AZ_RG" -n "$AZ_VM" --query storageProfile.osDisk.managedDisk.id -o tsv)"
aws ec2 create-snapshot --volume-id <root volume id> --description "valuepulse $(date +%F)"
gcloud --project "$GCP_PROJECT" compute disks snapshot vp-gcp-test --zone "$GCP_ZONE" --snapshot-names vp-$(date +%Y%m%d)
# on the VM
sudo docker compose start postgres arangodb qdrant api
```

On Azure, keep snapshots **outside** the environment's resource group if you want them to survive `azure.sh down`,
which deletes the whole group.

### Logical backups (per database, portable)

On the VM, in `/opt/valuepulse/deploy` (these mirror what `snapshot.sh` does locally):

```bash
B=~/backup/$(date +%Y%m%d-%H%M); mkdir -p "$B" && chmod 700 "$B"

# Postgres
sudo docker exec vp-postgres pg_dump -U valuepulse -d valuepulse -Fc --no-owner --no-acl -f /tmp/valuepulse.dump
sudo docker cp vp-postgres:/tmp/valuepulse.dump "$B/" && sudo docker exec vp-postgres rm /tmp/valuepulse.dump

# ArangoDB (collections; named graph definitions are kept separately, as snapshot.sh does)
sudo docker exec vp-arangodb sh -c 'rm -rf /tmp/vp-dump && arangodump --server.endpoint tcp://127.0.0.1:8529 --server.username root --server.password "$ARANGO_ROOT_PASSWORD" --server.database ValuePulse --output-directory /tmp/vp-dump --overwrite true --include-system-collections false >/dev/null && tar -C /tmp -czf /tmp/arango.tar.gz vp-dump && rm -rf /tmp/vp-dump'
sudo docker cp vp-arangodb:/tmp/arango.tar.gz "$B/" && sudo docker exec vp-arangodb rm /tmp/arango.tar.gz

# Qdrant (the snapshot is written to the qdrant-snapshots volume; copy it out)
sudo docker exec vp-api sh -c 'curl -fsS -X POST -H "api-key: $Qdrant__ApiKey" "http://vp-qdrant:6333/collections/metadata_collection/snapshots?wait=true"'
sudo docker exec vp-qdrant ls /qdrant/snapshots/metadata_collection/
sudo docker cp vp-qdrant:/qdrant/snapshots/metadata_collection/<snapshot name> "$B/qdrant-metadata.snapshot"

# CollabIQ calendars and mail accounts
sudo tar -C /opt/valuepulse/deploy -czf "$B/collab.tar.gz" collab
```

For the named graph definitions, run the `arangosh` export in `scripts/snapshot.sh` against `vp-arangodb`, or rely on
disk snapshots. Copy `$B` off the VM (for example to Blob Storage, S3 or Cloud Storage) and encrypt it: it contains
personal data and encrypted credentials. Keep the environment's settings folder with it — the backup is useless
without the matching `DP_APP_NAME` and passwords.

## Restore

**Whole VM:** create a disk from the snapshot and attach it as the OS disk (or create a new VM from it), keeping the
same public IP so DNS stays valid.

**Logical restore** (the same steps `setup.sh` uses for a first install), on the VM:

```bash
cd /opt/valuepulse/deploy
sudo docker compose stop api
# Postgres
sudo docker cp <backup>/valuepulse.dump vp-postgres:/tmp/v.dump
sudo docker exec vp-postgres pg_restore -U valuepulse -d valuepulse --clean --if-exists --no-owner --no-acl /tmp/v.dump
# ArangoDB
sudo docker cp <backup>/arango.tar.gz vp-arangodb:/tmp/arango.tar.gz
sudo docker exec vp-arangodb sh -c 'cd /tmp && tar -xzf arango.tar.gz && arangorestore --server.endpoint tcp://127.0.0.1:8529 --server.username root --server.password "$ARANGO_ROOT_PASSWORD" --server.database ValuePulse --create-database true --input-directory /tmp/vp-dump --overwrite true && rm -rf /tmp/vp-dump /tmp/arango.tar.gz'
#   named graphs: remote/arango-graphs.js with the saved graph definitions, as in setup.sh
# Qdrant: upload the snapshot to POST /collections/metadata_collection/snapshots/upload?priority=snapshot (see setup.sh)
sudo docker compose start api
```

Then run the [smoke checks](releases.md#3-smoke-checks). Test a restore into a throwaway VM at least once per quarter.

Do **not** use `scripts/<cloud>.sh fresh-data` to restore: it replaces the VM's data with a new snapshot of the
workstation's local development databases.

## Logs

| Need | Command |
|---|---|
| Last 200 lines, all containers | `scripts/<cloud>.sh logs` |
| One service | `scripts/<cloud>.sh logs api` (services: `web`, `api`, `postgres`, `arangodb`, `qdrant`, `sqlglot`, `decisioniq`, `gotenberg`, `trino`, `spark`, `airflow`, `collab-mail`, `collab-webmail`, `collab-calendar`, `jitsi-*`, `db-*`) |
| Follow live (on the VM) | `sudo docker compose logs -f --tail 100 api` |
| Caddy and certificates | `scripts/<cloud>.sh logs web` |
| Background jobs | `https://<host>/hangfire` (basic auth from `HangfireDashboard` settings) |
| Pipelines | `https://airflow.<host>` |
| Promotion and admin actions | The in-app audit log (for example `promotion.apply`) |

Container logs use Docker's `json-file` driver, rotated at 20 MB × 3 files per container, so they are short-lived.
For retention, ship them to Log Analytics, CloudWatch Logs or Cloud Logging (the cloud's agent on the VM, or a Docker
logging driver) — not configured by the kit.

## Monitoring and health

- **Health endpoint:** `GET https://<host>/api/health` returns `{"status":"ok"}` (anonymous). The API container also
  has a Docker health check on `/health` every 30 seconds; `scripts/<cloud>.sh status` shows it.
- **External uptime check (recommended):** point Azure Monitor availability tests, CloudWatch Synthetics or Cloud
  Monitoring uptime checks at the health endpoint and alert on failure. Also check `https://meet.<host>` if CollabIQ
  video is used.
- **In the app:** the Connections page's *Platform services* view runs live checks against each backing service.
- **VM metrics:** alert on CPU, memory (the VM has 8 GB of swap; sustained swapping means it is undersized), and disk
  usage above 80 %.
- **Certificates:** Caddy renews automatically; renewal needs port 80/443 reachable and DNS pointing at the VM.

## Upgrading

- **valuepulse:** deploy a new tag ([Releases](releases.md)). Third-party images are pinned in `compose.yml`
  (Postgres 17, ArangoDB 3.12.4, Qdrant 1.14.1, Airflow 2.10.5, Caddy 2.8.4, …); change versions through a release,
  test in UAT, and back up first — Postgres and ArangoDB major upgrades need a dump and restore.
- **Base images:** builds reuse cached base images on the VM. To pick up security patches, on the VM run
  `sudo docker compose build --pull` before a redeploy, or rebuild periodically.
- **Operating system:** `sudo apt-get update && sudo apt-get upgrade -y`, then `sudo reboot` in a window; all
  containers restart automatically (`restart: unless-stopped`).
- **Disk space:** each redeploy builds new images. Reclaim space with `sudo docker image prune -f` and
  `sudo docker builder prune -f`. Never run `docker volume prune` (it deletes data volumes of stopped services).

## Scaling

The kit runs everything on one VM, so scaling is vertical:

| Cloud | Resize (not in the kit; brief downtime) | Size variable for new VMs |
|---|---|---|
| Azure | `az vm resize -g $AZ_RG -n $AZ_VM --size <size>` | `AZ_SIZE` |
| AWS | Stop the instance, `aws ec2 modify-instance-attribute --instance-id <id> --instance-type <type>`, start | `AWS_TYPE` |
| Google Cloud | Stop, `gcloud compute instances set-machine-type vp-gcp-test --zone $GCP_ZONE --machine-type <type>`, start | `GCP_TYPE` |

Memory is the usual limit (Trino, Spark, Oracle, SQL Server and Jitsi are JVM- or memory-heavy). In prod, stop the
sample databases you don't need (`sudo docker compose stop db-oracle db-sqlserver db-mysql db-postgres`; a redeploy
starts them again) to free several GB. Disks can be grown online in each cloud, then extended inside Ubuntu.

Horizontal scaling and high availability need the managed architecture on each cloud page
(**Production hardening (recommended)**).

## Security

| Area | Today | Do for UAT and prod |
|---|---|---|
| Inbound ports | 80, 443, 25 (TCP) and 10000 (UDP) from anywhere; everything else internal | Close 25 and 10000 if CollabIQ mail or video isn't used |
| SSH | Port 22 from the workstation's public IP at creation time; key-only user `vpadmin` with passwordless sudo | Keep it narrow; prefer Azure Bastion, AWS Systems Manager Session Manager or IAP TCP forwarding and remove the rule; on Google Cloud check the default network's `default-allow-ssh` rule |
| HTTPS | Caddy with Let's Encrypt for every name, HSTS, `nosniff`, `Referrer-Policy` | — |
| Consoles | Trino and Spark behind Caddy basic auth; Airflow behind its own login; `/hangfire` behind basic auth | Restrict by source IP or remove the `trino.`, `spark.`, `airflow.` names in prod if not needed |
| Sample databases | Bound to the VM's 127.0.0.1 only | Stop them in prod |
| Secrets | Files on the VM, mode 600 | See [Secrets](secrets.md); remove upload copies from the admin home |
| Data at rest | Cloud default disk encryption | Customer-managed keys if your policy requires them |
| Outbound mail | Not enabled (clouds block port 25) | Configure a relay with SPF/DKIM if needed |
| Sign-in | Google / Microsoft OAuth; MFA available in the app | Register only the environment's redirect URIs; enforce MFA |

## Incident checklist

1. **Confirm and scope.** `curl -fsS https://<host>/api/health`; `scripts/<cloud>.sh status`. Is it everyone or one
   feature? One environment or all?
2. **Communicate.** Tell users and stakeholders the impact and the next update time.
3. **Look at the logs.** `scripts/<cloud>.sh logs api`, then `web` (certificates, routing), then the service the
   failing feature depends on (`postgres`, `arangodb`, `qdrant`, `trino` …).
4. **Check the VM.** On the VM: `df -h` (full disk), `free -h` (memory, swap), `sudo docker stats --no-stream`.
5. **Recent change?** If a release went out, [roll back](releases.md#rollback). If content was promoted, apply the
   previous bundle.
6. **Restart narrowly.** `sudo docker compose restart api` (or the failing service) before restarting everything;
   `sudo docker compose up -d` brings back anything that stopped.
7. **External dependencies.** AI provider status and key validity; OAuth provider; DNS still resolves to the VM IP.
8. **Security incident?** Rotate the affected [secrets](secrets.md#rotation), restrict the firewall, snapshot the disk
   for forensics before changing it.
9. **Afterwards.** Write down timeline, cause and follow-ups; add a check or alert that would have caught it.

## Cost control

- Each kit VM costs ≈ $0.25–0.30 per hour while it runs. A stopped (on Azure, deallocated) VM still bills its disk and
  public IP, about $10 a month.
- **Let a demo VM sleep when nobody uses it** and wake it from a link. See
  [Sleep and wake a demo VM](demo-vm-sleep.md).
- **Tear down dev and UAT when idle:** `scripts/<cloud>.sh down`. Bring them back with `up` (≈30 minutes plus sample
  database loading) — but first back up anything you need: `down` deletes the disk.
- Tag-based cost reports: the kit tags resources `app=valuepulse` (Azure also `purpose=test`; Google Cloud uses
  labels). Set a budget with alerts per subscription, account or project.
- After `down`, verify that nothing remains (commands on each cloud page) and delete leftover DNS records if the
  script printed them for manual removal.
- Snapshots and backups cost storage; set retention (for example 7 daily, 4 weekly) and delete old ones.
- AI usage is billed by the AI providers per environment key; use separate keys per environment and set provider-side
  spend limits.

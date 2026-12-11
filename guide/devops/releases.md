---
title: Releases
description: Promote valuepulse code from dev to UAT to prod with release tags, smoke-test each environment, roll back, and promote dashboards, data products and saved queries with vpctl.
---
Two things move between environments, by different routes:

| What | How | Page section |
|---|---|---|
| **Code** (API, web app, services, schema migrations) | A git tag, deployed to each environment with `scripts/<cloud>.sh redeploy` | [Promoting code](#promoting-code) |
| **Content** (dashboards, data products with their models, saved queries) | `vpctl export` → `plan` → `apply` | [Promoting content with vpctl](#promoting-content-with-vpctl) |

Users, sharing, grants, alerts, subscriptions and certifications are **not** promoted; each environment manages
its own.

## Promoting code

The kit deploys **the commit checked out in the repository clone `REPO`**, and the VM fetches that commit from GitHub.
`bundle.sh` refuses a commit that is not on any pushed branch ("isn't on GitHub yet: push it first") and warns if the
clone has uncommitted changes under `backend/`, `frontend/` or `deploy/`. There is no separate "deploy tag" option;
you select the release by checking it out.

### 1. Cut a release

```bash
git -C "$REPO" checkout main && git -C "$REPO" pull
git -C "$REPO" tag -a v1.4.0 -m "ValuePulse 1.4.0"
git -C "$REPO" push origin v1.4.0
```

The tagged commit must also be on a pushed branch (for example `main` or `release/1.4`).

### 2. Deploy the tag to each environment, in order

For each environment, select its settings ([Environments → Keeping three settings sets](environments.md#keeping-three-settings-sets)),
check out the tag, and redeploy:

```bash
ln -sfn ~/valuepulse-envs/uat deploy/.out
export ROOT_DOMAIN=uat.example.com            # plus the cloud's own variables, e.g. AZ_RG / AZ_VM
git -C "$REPO" fetch --tags && git -C "$REPO" checkout v1.4.0
scripts/azure.sh redeploy
```

`redeploy` regenerates settings (keeping passwords), bundles the migrations, copies them, and on the VM fetches the
commit, rebuilds every image, applies the migrations and restarts the containers. Data is kept.

> **Important — keep the bundle in step with the tag.** `bundle.sh` generates the migrations script
> (`dotnet ef migrations script --idempotent --no-build`) and copies the WorkIQ editor bundles **from the workstation's
> development workspace**, not from the tagged commit. Before deploying a tag, make sure the workspace backend is at
> the same version and built, or the schema applied can differ from the code deployed. Building on each VM also means
> UAT and prod get images built separately from the same commit, not the identical image (see
> [Production hardening](#production-hardening-recommended)).

Order:

1. **Dev** — deploy, run the smoke checks.
2. **UAT** — deploy the same tag, run the smoke checks, then the business test cycle. Record the sign-off (approver,
   date, tag) in the release's pull request or issue.
3. **Prod** — [back up](operations.md#backups) first, then deploy the same tag in an agreed window, run the smoke
   checks, keep the previous tag's name at hand for rollback.

### 3. Smoke checks

Run after every deployment. The kit already performs the first two: `setup.sh` waits for the API's `/health` inside
the VM, and the deploy command polls `https://<host>/api/health` for up to five minutes.

| Check | How | Pass |
|---|---|---|
| Containers | `scripts/<cloud>.sh status` | Every container `Up` (the API shows `healthy`) |
| Health endpoint | `curl -fsS https://azure.uat.example.com/api/health` | `{"status":"ok"}` |
| Sign-in | Sign in with Google or Microsoft in a private window | You land on the home page; no redirect error |
| PulseIQ | Ask a known question about a certified data product (keep one standard question per environment) | An answer with its basis, no error |
| WorkIQ | Create a document, type, save, reload | The document opens with the saved text |
| Engines (if used) | Open `https://trino.<host>` | Trino UI after basic auth |

If any check fails in UAT or prod, stop and roll back.

## Rollback

**Code only (no schema change in the release):**

```bash
git -C "$REPO" checkout v1.3.2
scripts/<cloud>.sh redeploy
```

**Release with database migrations:** migrations only move forward (redeploying an older tag
does not undo migrations already applied), so older code may not run against the newer schema. Restore the backup taken before the release, then
redeploy the previous tag:

1. Stop the API: `scripts/<cloud>.sh ssh`, then `cd /opt/valuepulse/deploy && sudo docker compose stop api`.
2. Restore Postgres, ArangoDB and Qdrant from the pre-release backup ([Operations → Restore](operations.md#restore)),
   or restore the whole disk from a cloud snapshot.
3. `git -C "$REPO" checkout <previous tag>` and `scripts/<cloud>.sh redeploy`.
4. Run the smoke checks.

Do not use `fresh-data` to roll back: it replaces the data with a snapshot of a **developer's local** databases.

## Promoting content with vpctl

`vpctl` (in `local-dev/promotion/`) moves **dashboards (PulseBI boards), data products (asset and 360) with their
ontology, semantic views and KPIs, and the saved queries they use** between environments. IDs differ per
environment, so an export writes *logical references* (connection names, product kind + name, query names, people's
emails), and the target resolves them.

### Setup, once per environment

1. Create the target's connections and **sync their catalogs**: the tables must exist in the target.
2. Create an **integration** (Access management → Integrations) in each environment, with a role that can read
   dashboards and products (source) or create and update them (target: `bi:biBoardCreate/Update`,
   `products:productCreate/Update`).
3. List the environments in `vpctl.json`. For a kit environment use the **`/api` base URL** — the promotion endpoints
   are under `/api`, and `/api/oauth/token` reaches the API's token endpoint too:
   ```json
   { "environments": {
       "dev":  { "url": "https://azure.dev.example.com/api" },
       "uat":  { "url": "https://azure.uat.example.com/api" },
       "prod": { "url": "https://azure.example.com/api" } } }
   ```
4. Provide credentials through the environment (never in files): `VPCTL_<ENV>_CLIENT_ID` and
   `VPCTL_<ENV>_CLIENT_SECRET` (for example `VPCTL_PROD_CLIENT_SECRET`). For local testing only,
   `VPCTL_<ENV>_TOKEN_FILE` can point at a bearer token.
5. Write a **mapping file** per target for names that differ, for example `mappings/prod.json`:
   ```json
   { "connections": { "Snowflake dev": "Snowflake prod" },
     "databases":   { "Snowflake dev": { "VALUEPULSE_DEV": "VALUEPULSE_PROD" } } }
   ```
   Database renames are also applied to SQL text where the name qualifies a table.

### Day to day

```bash
vpctl export --env dev  --boards 3375643 --products 208 -o bundles/sales.json
git add bundles/sales.json && git commit -m "Sales dashboard v2"     # review the diff in a pull request
vpctl plan   --env uat  bundles/sales.json --map mappings/uat.json
vpctl apply  --env uat  bundles/sales.json --map mappings/uat.json
vpctl plan   --env prod bundles/sales.json --map mappings/prod.json
vpctl apply  --env prod bundles/sales.json --map mappings/prod.json
```

- `plan` shows what would be created, updated or is missing and changes nothing.
- `apply` re-runs the plan and **refuses if it has any error**, so nothing is half-promoted; it writes in dependency
  order (asset products → 360 products → semantic views and KPIs → ontologies → saved queries → dashboards). Running
  it again reports `unchanged`.
- Exit codes: `0` ok, `1` the plan or apply has errors, `2` usage or connection problems.
- Every export and apply is in the audit log (`promotion.export`, `promotion.apply`).
- **Rollback** = apply the previous bundle from git.
- A promoted change to a certified dashboard or ontology must be **certified again** in the target; KPIs are
  re-validated against the target's data.

### CI and approvals for content

`local-dev/promotion/ci/promote.yml` is a GitHub Actions example for a repository that holds `bundles/`, `mappings/`,
`vpctl.json` and `tools/vpctl.py`: it runs `plan` on pull requests and `apply` on merge to `main`, in the GitHub
Environment `production`. Configure **required reviewers** on that environment so every apply waits for approval, and
store `VPCTL_PROD_CLIENT_ID` / `VPCTL_PROD_CLIENT_SECRET` as environment secrets. Add a similar job for `uat`.

## Approvals

What the kit gives you today is manual: whoever runs `redeploy` decides. Recommended controls:

- Only release tags go to UAT and prod; tags are created from reviewed, merged pull requests.
- A named approver signs off UAT before prod, recorded on the release pull request or issue.
- Prod deployment access (cloud credentials, the prod settings folder, the SSH key) is limited to the operators on
  call.
- Content promotion to prod runs only through CI with a GitHub Environment approval (above).

## Production hardening (recommended)

> **Guidance only.** The repository has no CI/CD pipeline for code today, and the kit builds images on each VM. This
> is the recommended target.

**Build once, promote the image.** A GitHub Actions workflow builds every image once per commit
(`deploy/docker/api.Dockerfile`, `web.Dockerfile`, `sqlglot.Dockerfile`, `backend/decisioniq_api`, `deploy/docker/trino`,
`deploy/docker/spark`), tags it with the git SHA, pushes it to the cloud registry (ACR / ECR / Artifact Registry), and
records the digests. Dev, UAT and prod then deploy **the same digests**; only configuration and secrets differ.

**GitHub Environments.** Define `dev`, `uat` and `prod` environments. Each holds its own cloud credentials (OIDC
federation, not stored keys) and variables. `prod` has required reviewers and only allows deployment from tags.

**Pipeline stages (sketch, not a file in the repository):**

```yaml
on: { push: { tags: ["v*"] } }
jobs:
  build:   # build + scan + push images tagged ${{ github.sha }}; generate the EF idempotent migrations script as an artifact
  deploy-dev:   { needs: build,      environment: dev }
  deploy-uat:   { needs: deploy-dev, environment: uat }
  deploy-prod:  { needs: deploy-uat, environment: prod }   # waits for approval
# each deploy job: back up / snapshot the database → run migrations as a one-off job → deploy the new revision
# with no traffic → smoke checks against it → shift traffic → keep the previous revision for rollback
```

- **Migrations step:** run the idempotent migrations script generated **from the same commit** as a one-off job
  (Container Apps job, ECS task, Cloud Run job) before the new revision takes traffic. Keep migrations
  backward-compatible for one release (expand, then contract) so blue/green and rollback stay possible.
- **Blue/green:** Container Apps revisions, CodeDeploy for ECS, or Cloud Run revision traffic splitting. Rollback is
  shifting traffic back to the previous revision.
- **Smoke checks in CI:** the health endpoint and a scripted sign-in/API check against the new revision before
  traffic moves.

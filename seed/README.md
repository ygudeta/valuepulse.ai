# Sample data products

A fresh ValuePulse install starts empty. This folder gives it five ready-made data products on the
[BIRD](https://bird-bench.github.io/) dev databases, so there is something to explore, ask questions about and build
dashboards on from the first sign-in.

## What you get

| Product | Engine | Tables | KPIs | Dashboard | Saved queries |
|---|---|---|---|---|---|
| Thrombosis Prediction 360 | PostgreSQL | 3 | 219 | Thrombosis Key Metrics Monthly Trends | 3 |
| Formula 1 360 | PostgreSQL | 13 | 54 | Formula 1 Season Overview | 3 |
| Superhero 360 | MySQL | 10 | 42 | Superhero Universe Overview | 3 |
| Student Club 360 | MySQL | 8 | 34 | Student Club Budget & Events | 3 |
| Debit Card Specializing 360 | MySQL | 5 | 21 | Debit Card Spending Overview | 3 |

Each product comes with one asset product per table and a 360 product over them, plus:

- a **semantic view** per table (measures, dimensions, relationships — the product's semantics YAML is built from these);
- a **business glossary** and the tables' **KPIs**;
- the 360 product's **ontology** (entities, relationships, rules), reviewed and **certified** after it is applied;
- one **demo dashboard** and three **saved queries**.

The glossaries are applied as drafts: certifying one needs a second person (four-eyes review), which a fresh install
doesn't have yet.

The data itself is not in this folder: `setup.sh --with-samples` downloads the BIRD dev set and loads it into the sample
PostgreSQL and MySQL containers (`deploy/samples/load_bird.py`). These files hold only what ValuePulse adds on top.

**Licence.** BIRD is published under CC BY-NC 4.0 (non-commercial use, with attribution). The product files are derived
from its schemas and contents (names, descriptions, sample values in KPIs and dashboards), so the same terms apply to them.

## How to run

`./setup.sh --with-samples` runs `seed/seed.sh` after the sample databases are loaded; `./setup.sh seed` runs it
again. It is idempotent: a second run changes nothing that is already in place.

By hand:

```bash
VP_API_URL=http://localhost:8080/api VP_SIGNIN_URL="$(./setup.sh signin-link)" seed/seed.sh            # apply
VP_API_URL=http://localhost:8080/api VP_SIGNIN_URL="$(./setup.sh signin-link)" seed/seed.sh --plan     # dry run
seed/seed.sh --only formula-1.json                                                                    # one product
```

What it does, per product file:

1. **Connection.** Reuses a connection with the product's name (`BIRD · formula_1 · PostgreSQL`), or creates it.
   Creating it starts the usual catalog sync (and, with an AI key, the AI enrichment of each table).
2. **Waits** until the catalog has the product's tables and the sync steps have finished (or stalled: without an AI
   key the AI steps fail and the steps after them never run; after `VP_SEED_STALL` seconds it goes on).
3. **Plan, then apply** the file through the promotion API (`POST /promotion/plan`, `/promotion/apply` — the same as
   `vpctl`). Apply refuses a plan with errors, so nothing is half-applied. With `replaceKpis` the file's KPIs become
   the tables' only KPIs (the ones the sync generated are removed), so they aren't listed twice.
4. **Certifies the ontology** (marks every entity reviewed, then certifies).

Then it queues a search re-index (`/api/admin/search/reindex-all`, needs a back-office admin — the bootstrap
Superadmin is one).

### Sign-in (first match wins)

| Setting | What |
|---|---|
| `VP_TOKEN` | a bearer token |
| `VP_TOKEN_FILE` | a file with a bearer token |
| `VP_CLIENT_ID`, `VP_CLIENT_SECRET` | an integration (Access management → Integrations), OAuth client credentials. Its role needs `products:productCreate/Update/Certify`, `bi:biBoardCreate/Update`, `connections:connectionCreate`. It is not a back-office admin, so the re-index is skipped. |
| `VP_SIGNIN_URL` | `setup.sh`'s administrator sign-in link (`./setup.sh signin-link`). The link is opened once; the browser session it starts is used with the app's Origin (`VP_APP_URL`) and the antiforgery token, like the web app. This is what `setup.sh` passes. |

### Other settings

| Setting | Default | What |
|---|---|---|
| `VP_API_URL` (or `VP_URL`) | `http://localhost:5276` | the API (`setup.sh`: `<app>/api`) |
| `VP_SAMPLE_ENGINES` | all | only products on these engines, e.g. `postgres,mysql` |
| `VP_SAMPLES_PG_HOST` / `_PORT` / `_USER` / `_PASSWORD` | `setup.sh`: `local-postgres`, `5432`, `SRC_PG_USER`, `SRC_PG_PASSWORD` | the PostgreSQL samples, **as the API reaches them** |
| `VP_SAMPLES_MYSQL_HOST` / `_PORT` / `_USER` / `_PASSWORD` | `setup.sh`: `local-mysql`, `3306`, `SRC_MYSQL_USER`, `SRC_MYSQL_PASSWORD` | the MySQL samples |
| `VP_SEED_TIMEOUT` | `2700` | seconds to wait for a connection's catalog |
| `VP_SEED_STALL` | `180` | seconds without progress after which queued sync steps count as never running |
| `VP_SEED_REPLACE_KPIS` | `1` | `0` keeps the KPIs the sync generated next to the file's |
| `VP_SEED_REINDEX` | `1` | `0` skips the search re-index |

Outside `setup.sh` (no `VP_NETWORK`), a product whose engine has no `VP_SAMPLES_<ENGINE>_HOST` and no existing
connection is skipped. `--map mapping.json` renames connections or databases as in `vpctl` (see
`local-dev/promotion/README.md`).

## Files

```
seed/
  seed.sh                  entry point (runs tools/seed.py; Python 3 standard library only)
  products/manifest.json   the products: file, product, dashboard (name + stable key), saved queries, connection, what to certify
  products/*.json          one promotion bundle (valuepulse.bundle/v1) per product, plus a "seed" block
  tools/seed.py            apply (plan → apply → certify → re-index)
  tools/export.py          rebuild the files from a source environment
  tools/scan.py            personal-data and secrets scan
  tools/vp.py              API client (sign-in options above)
  warehouses/              optional: the same products on Snowflake, BigQuery or Databricks (Iceberg tables)
```

A product file is exactly what `POST /promotion/export` (and `vpctl export`) writes, made environment-neutral:
connections and tables are referenced by the seed's connection names; people are the placeholder `admin` (the
importer becomes the owner); dashboards have stable keys (`seed-formula-1`); widget-level copies of product records
are dropped; the saved queries in the manifest are added; and a `seed` block names the connection to create and what
to certify. Promotion leaves out sharing, grants, alerts, subscriptions, KPI test results and certifications by design
(see `local-dev/promotion/README.md`); the seed re-certifies the ontologies itself.

## How to re-export

1. Build or change the products in a **test company** that holds nothing else — never in a real organisation's
   company. Keep the names in `products/manifest.json` (product, dashboard, saved queries) or update the manifest.
2. Sign in to that environment (any of the sign-in settings above, as a user of the test company) and run:

   ```bash
   VP_URL=http://localhost:5276 VP_TOKEN_FILE=… VP_SCAN_DENY="First Last,Other Person" python3 seed/tools/export.py
   ```

   It exports each product with its dashboard, normalises it, and **writes a file only when the personal-data scan
   is clean** (emails, IP addresses and host names, credential-like strings, keys such as `password`, `custodians`,
   `thread`, and any name in `VP_SCAN_DENY` — put the people of the source company there). `--dry-run` exports and
   scans without writing; `--only formula-1.json` does one product.
3. `python3 seed/tools/scan.py` re-scans the files; review the diff before committing.

The current files were exported from a local test company ("Promotion Target"): its BIRD connections were created
through the API, the products generated by the app (asset products, 360 products, glossaries and ontologies by its AI;
KPIs and semantic views by the connection sync), dashboards added with `POST /bi/from-answer` and saved queries with
`POST /explorer`.

## Warehouses (optional)

`seed/warehouses/seed-warehouse.sh` puts BIRD samples (default Thrombosis Prediction and Formula 1) into
**Apache Iceberg tables** in Snowflake, BigQuery or Databricks, in one schema / dataset `valuepulse_samples`, so the
composable engines (Trino, Spark, DuckDB) can read them through the warehouse's Iceberg REST catalog with vended
credentials. Then it creates (or updates) the ValuePulse connection `BIRD samples · <Warehouse>`, registers the
Iceberg catalog `bird_samples_<warehouse>` on the composable engines, and applies the product files retargeted at
those tables.

```bash
seed/warehouses/seed-warehouse.sh snowflake --check                           # read-only: what's missing
seed/warehouses/seed-warehouse.sh snowflake --dry-run                         # print every SQL / CLI call, run nothing
seed/warehouses/seed-warehouse.sh snowflake                                   # load, connect, register, seed
seed/warehouses/seed-warehouse.sh bigquery --products formula-1 --skip-load    # retarget + seed only
seed/warehouses/seed-warehouse.sh databricks --teardown                       # remove it all again
```

**Writes to the warehouse you point it at.** Every step is idempotent: tables are `CREATE OR REPLACE`d (BigQuery:
dropped and created again on an emptied location), the connection is updated when it exists, an engine catalog is
added once, and the products are applied by the seed above. `--teardown` drops the schema / dataset (the whole database / catalog when the script created it, and the
Snowflake external volume if it created that), deletes the staged files, and removes the products,
dashboards, saved queries, engine catalog and connection it made in ValuePulse.

Retargeting keeps the table and column names of the PostgreSQL / MySQL samples (quoted where needed), rewrites the
table references and transpiles every SQL text (KPIs, semantic views, dashboard widgets, saved queries) with sqlglot
to the warehouse's dialect. Product, dashboard and query names get a ` · <Warehouse>` suffix so they live next to the
PostgreSQL / MySQL ones. What doesn't transpile is left out and listed (today: 2 of Thrombosis' 219 KPIs).
The KPIs are re-validated by the app against the warehouse after they are applied.

Run `--check` first: it only reads (SHOW / DESC, API GETs, IAM policies) and prints each missing privilege or
setting with the command that fixes it. The full list, with how to check each one by hand, is in the user guide:
[Iceberg on Snowflake, Databricks and BigQuery: permissions and external access](../guide/data-products/iceberg-warehouse-permissions.md).

Needs Python 3 (the script installs `sqlglot` into `seed/warehouses/.venv`), the BIRD dev set
(`VP_BIRD_DEV_DIR` = the folder holding `<db>/<db>.sqlite`), the sign-in settings above, and per warehouse:

**Snowflake** — Snowflake-managed Iceberg tables (`CATALOG = 'SNOWFLAKE'`), read through Horizon.
- Load with the Snowflake CLI (`snow`, `VP_SNOWFLAKE_CLI_CONNECTION` = its connection name).
- `VP_SNOWFLAKE_DATABASE`: an existing database; leave it unset to have the script create (and `--teardown` drop)
  `VALUEPULSE_SAMPLES`, which needs `CREATE DATABASE` on the account. `VP_SNOWFLAKE_ACCOUNT`, `VP_SNOWFLAKE_WAREHOUSE`, `VP_SNOWFLAKE_ROLE`,
  `VP_SNOWFLAKE_USER` and `VP_SNOWFLAKE_PRIVATE_KEY_FILE` (key pair: what Horizon's catalog tokens need) or
  `VP_SNOWFLAKE_PASSWORD` (SQL only).
- Storage: `VP_SNOWFLAKE_EXTERNAL_VOLUME` (default `SNOWFLAKE_MANAGED`, Snowflake's own storage). To have the script
  create a volume on your bucket give `VP_SNOWFLAKE_VOLUME_URL` (`s3://…`, `gcs://…`, `azure://<account>.blob.core.windows.net/<container>/…`)
  and `VP_SNOWFLAKE_VOLUME_AWS_ROLE_ARN` (S3) or `VP_SNOWFLAKE_VOLUME_AZURE_TENANT_ID` (Azure); then grant Snowflake's
  identity (`DESC EXTERNAL VOLUME`) access to the bucket.
- Privileges: the loading role — `USAGE` on the database and warehouse, `CREATE SCHEMA` on the database, `USAGE` on
  the external volume (`CREATE EXTERNAL VOLUME` on the account, usually ACCOUNTADMIN, only to create one). The
  ValuePulse user's role — `USAGE` on database, schema and warehouse, `SELECT` on the tables (owning them is enough).

**BigQuery** — BigQuery tables for Apache Iceberg (BigLake Iceberg tables) on a Cloud Storage bucket, read through the
BigLake metastore Iceberg REST catalog.
- Load with `bq` and `gcloud` (signed in).
- `VP_BIGQUERY_PROJECT`, `VP_BIGQUERY_LOCATION` (default `US`), `VP_BIGQUERY_BUCKET`, `VP_BIGQUERY_CONNECTION`
  (`project.location.connection_id`, a Cloud resource connection), `VP_BIGQUERY_KEY_FILE` (service account key JSON for
  ValuePulse), `VP_BIGQUERY_ICEBERG_WAREHOUSE` (the engines' REST catalog warehouse, default `bq://projects/<project>`;
  `bl://projects/<project>/catalogs/<catalog>` for a BigLake metastore catalog with vended credentials, named in
  `VP_BIGQUERY_ICEBERG_CATALOG` so `--check` can verify it). The project must exist; the dataset is created.
- Privileges: the loading account — `roles/bigquery.dataEditor` and `roles/bigquery.jobUser` on the project,
  `roles/bigquery.connectionUser` on the connection, `roles/storage.objectAdmin` on the bucket. The connection's service
  account — `roles/storage.objectAdmin` on the bucket. ValuePulse's service account — `roles/bigquery.dataViewer`,
  `roles/bigquery.jobUser`, `roles/biglake.viewer` (catalog reads) and `roles/storage.objectViewer` on the bucket.

**Databricks** — Unity Catalog managed Iceberg tables (`USING ICEBERG`), read through UC's Iceberg REST endpoint. Where
managed Iceberg isn't available set `VP_DATABRICKS_TABLE_FORMAT=uniform`: Delta tables with UniForm Iceberg reads.
- Uses the REST API only (no CLI): `DATABRICKS_HOST`, `DATABRICKS_TOKEN`, `VP_DATABRICKS_WAREHOUSE_ID` (SQL warehouse),
  `VP_DATABRICKS_CATALOG`: an existing catalog; leave it unset to have the script create (and `--teardown` drop)
  `valuepulse_samples`, which needs `CREATE CATALOG` on the metastore and, when the metastore has no storage root,
  `VP_DATABRICKS_MANAGED_LOCATION`. `VP_DATABRICKS_READER`: the principal of ValuePulse's token; the load grants it
  `USE CATALOG`, `USE SCHEMA`, `SELECT` and `EXTERNAL USE SCHEMA`.
- Privileges: `USE CATALOG` and `CREATE SCHEMA` on the catalog (then owner of the schema: `CREATE TABLE`,
  `CREATE VOLUME`, `READ/WRITE VOLUME`), `CAN USE` on the SQL warehouse; for the engines, `EXTERNAL USE SCHEMA` on the
  schema and the metastore's **External data access** turned on.

Engines: `VP_SEED_ENGINES` (engine keys, default every composable engine of the company) and `VP_ENGINE_CATALOG`
(catalog name, default `bird_samples_<warehouse>`). With no engines configured, the catalog step is skipped; run the
script again (`--skip-load`) after adding one. Generated files go to `seed/warehouses/out/<warehouse>/` (not committed).

---
title: "Iceberg on Snowflake, Databricks and BigQuery: permissions and external access"
description: "The privileges and settings you need to create Apache Iceberg tables in a warehouse, read them in valuepulse, and let Trino, Spark or DuckDB read them through the warehouse's Iceberg catalog."
---

valuepulse can read Apache Iceberg tables in Snowflake, Databricks and Google BigQuery twice over: through the
warehouse itself (an ordinary connection), and through the warehouse's Iceberg REST catalog, so a composable engine
(Trino, Apache Spark or DuckDB) reads the same tables straight from storage. The second way needs a few settings that
are easy to miss. This page lists them per warehouse, with a way to check each one.

The sample-data script `seed/warehouses/seed-warehouse.sh` uses exactly these permissions. Run it with `--check`
first: it only reads, and prints what is missing.

## Before you start

- Decide who does what. Usually one account **creates** the tables (a data engineer or an admin), and the account in
  the valuepulse connection only **reads** them. The tables below keep the two apart.
- You need an admin of the warehouse for the account-level settings marked **admin**.
- In valuepulse you need permission to create connections. See [Connect a data source](connect-a-data-source.md).

## Snowflake

Snowflake-managed Iceberg tables (`CATALOG = 'SNOWFLAKE'`), read by the engines through **Horizon**, Snowflake's
Iceberg REST catalog.

| What | Creating the tables | Reading in valuepulse | Engines (Horizon) |
| --- | --- | --- | --- |
| Database | `CREATE DATABASE` on the account, or an existing database with `CREATE SCHEMA` | `USAGE` on the database and schema | same as reading |
| Warehouse | `USAGE` on the warehouse | `USAGE` on the warehouse | — |
| Storage | `USAGE` on the external volume; `CREATE EXTERNAL VOLUME` on the account (**admin**) to make one. `SNOWFLAKE_MANAGED` needs nothing | — | — |
| Tables | owner (`CREATE ICEBERG TABLE` in the schema) | `SELECT` | `SELECT` |
| Sign-in | any | user and password, or a key pair | a **key pair** on the user: the catalog token is signed with it |
| Network | — | the user's network policy allows the valuepulse server | and the engines' address |

Easy to miss:

1. **Key pair on the user.** Check: `DESC USER <user>;` shows `RSA_PUBLIC_KEY_FP`. Set it with
   `ALTER USER <user> SET RSA_PUBLIC_KEY = '<public key>';` and put the private key in the connection (**Key Pair**).
2. **Network policy.** Check: `SHOW PARAMETERS LIKE 'NETWORK_POLICY' IN USER <user>;` (and `IN ACCOUNT`), then
   `DESC NETWORK POLICY <name>;` — the allowed list must include the valuepulse server, and the engines when they read.
3. **Horizon reads for the role.** The engines ask for the role in the token (`session:role:<role>`). Check:
   `SHOW GRANTS TO ROLE <role>;` lists `USAGE` on the database and schema and `SELECT` on the tables.
4. **External volume on your own bucket.** Snowflake's identity must be allowed on the bucket. Check:
   `DESC EXTERNAL VOLUME <name>;` shows the identity to grant (an AWS role ARN, a GCS service account, or an Azure
   consent URL).

## Databricks

Unity Catalog managed Iceberg tables (`USING ICEBERG`), or Delta tables with UniForm Iceberg reads where managed
Iceberg isn't available, read by the engines through Unity Catalog's Iceberg REST endpoint.

| What | Creating the tables | Reading in valuepulse | Engines (UC Iceberg REST) |
| --- | --- | --- | --- |
| Catalog | `CREATE CATALOG` on the metastore (and a managed storage location when the metastore has none), or an existing catalog with `USE CATALOG` + `CREATE SCHEMA` | `USE CATALOG` | `USE CATALOG` |
| Schema | owner, or `CREATE TABLE` (+ `CREATE VOLUME`, `READ VOLUME`, `WRITE VOLUME` to stage files) | `USE SCHEMA`, `SELECT` | `USE SCHEMA`, `SELECT` and **`EXTERNAL USE SCHEMA`** |
| SQL warehouse | `CAN USE` | `CAN USE` | — |
| Metastore | — | — | **External data access** turned on (**admin**) |
| Sign-in | personal access token | personal access token (the connection's **Password**) | the same token |

Easy to miss:

1. **External data access** on the metastore. Without it the catalog lists tables but vends no storage credentials,
   so engines can't read data. A metastore admin turns it on in **Catalog Explorer → (gear) → Metastore**. Check:
   `GET /api/2.1/unity-catalog/metastores/<id>` returns `"external_access_enabled": true`.
2. **`EXTERNAL USE SCHEMA`** for the principal of the token valuepulse uses — it is not part of `ALL PRIVILEGES`.
   Grant it with `GRANT EXTERNAL USE SCHEMA ON SCHEMA <catalog>.<schema> TO <principal>`. Check:
   `GET /api/2.1/unity-catalog/effective-permissions/schema/<catalog>.<schema>`. On Databricks Free Edition the
   default-storage schemas don't allow it; use a catalog on your own storage.
3. **Managed Iceberg.** If `CREATE TABLE … USING ICEBERG` is refused, the preview isn't enabled for the workspace:
   use Delta with UniForm (`delta.universalFormat.enabledFormats = 'iceberg'`).

## BigQuery

BigQuery tables for Apache Iceberg (BigLake Iceberg tables) on a Cloud Storage bucket, read by the engines through the
BigLake metastore Iceberg REST catalog.

| What | Creating the tables | Reading in valuepulse | Engines (BigLake metastore) |
| --- | --- | --- | --- |
| Project | `roles/bigquery.dataEditor` and `roles/bigquery.jobUser` (creates the dataset) | `roles/bigquery.dataViewer` and `roles/bigquery.jobUser` | `roles/biglake.viewer` |
| Connection | a Cloud resource connection; `roles/bigquery.connectionUser` on it | — | — |
| Bucket | `roles/storage.objectAdmin` (staging files) **and** the connection's service account with `roles/storage.objectAdmin` | — | `roles/storage.objectViewer`, or vended credentials |
| APIs | BigQuery, BigQuery Connection, Cloud Storage | BigQuery | **BigLake API** |
| Sign-in | `gcloud auth login` | a service account key (the connection's **Service Account**) | the same service account |

Easy to miss:

1. **BigLake API enabled.** Check: `gcloud services list --enabled --project <project> | grep biglake`. Enable with
   `gcloud services enable biglake.googleapis.com`.
2. **The connection's service account on the bucket.** BigQuery writes the Iceberg files as that account. Check:
   `bq show --connection <project>.<location>.<connection>` shows the account;
   `gcloud storage buckets get-iam-policy gs://<bucket>` lists it with `roles/storage.objectAdmin`.
3. **A BigLake metastore catalog with vended credentials**, so engines get short-lived storage access instead of a
   bucket key. Check: `gcloud alpha biglake iceberg catalogs describe <catalog> --project <project>` shows vended
   credentials. The engine catalog's warehouse is then `bl://projects/<project>/catalogs/<catalog>`.

## Steps

1. Ask the warehouse admin for the settings marked **admin** above.
2. Create the tables with the creating account (or let `seed/warehouses/seed-warehouse.sh` do it for the samples:
   `seed-warehouse.sh <warehouse> --check`, then without `--check`).
3. In valuepulse, [connect the warehouse](connect-a-data-source.md) with the reading account.
4. On the **Connections** page, under **Composable engines**, open your engine and add a catalog for that connection.
   Click **Test**: it lists the tables (the catalog works) and reads one (storage access works).

## What happens next

- Explorer's **Where this query runs** lists the engine for the warehouse's tables; the same SQL runs there.
- If the engine test lists tables but can't read one, storage access is missing: check external data access
  (Databricks), the key pair and network policy (Snowflake), or vended credentials and bucket access (BigQuery).

## Related

- [Connect a data source](connect-a-data-source.md)
- [Query data in Explorer](query-data-in-explorer.md)
- [Troubleshooting](../troubleshooting.md)

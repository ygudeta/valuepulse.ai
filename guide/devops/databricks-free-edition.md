---
title: "Use Databricks Free Edition"
description: "What works when you test valuepulse against a Databricks Free Edition workspace, what doesn't, and how to copy tables between workspaces."
---

Databricks Free Edition is a no-cost, serverless-only workspace. It is good enough to test most of valuepulse's
Databricks features, but not the parts that need GPUs or that read table files from outside Databricks. Keep a paid
workspace for those tests.

## What works

| Feature | Use in valuepulse |
|---|---|
| Serverless SQL warehouse | Connections, Explorer queries, profiling, quality reports, PulseIQ answers |
| Unity Catalog (catalogs, schemas, tables, views) | Browsing, lineage and column lineage, metadata refresh |
| Volumes and the Files API | Uploading files (for example to load tables, below) |
| Delta tables | Everything that queries through the SQL warehouse |
| Iceberg REST catalog (metadata) | Listing namespaces and tables, reading table metadata |
| Model serving endpoints for the `gpt-oss` models | An AI model option for testing; see [Configure AI models](../admin/configure-ai-models.md) |

Connect it like any Databricks workspace. See
[Connect a data source](../data-products/connect-a-data-source.md).

## What doesn't work

- **No GPU compute**, so DecisionIQ's cuOpt solver can't run there. Use the CPU solvers or a paid workspace. See
  [Manage solvers](../decisioniq/manage-solvers.md).
- **External engines can't read Iceberg data files.** Free Edition keeps tables in *default storage* that Databricks
  manages. The Iceberg REST catalog returns metadata, but Trino, Spark or DuckDB outside Databricks don't get
  credentials for the data files:
  - `GRANT EXTERNAL USE SCHEMA` doesn't apply to schemas in default storage.
  - You can't create storage credentials or external locations, so you can't move a schema to your own storage.
- Anything that depends on those two (composable engines over Unity Catalog, GPU optimization) needs a paid workspace.

## Copy tables between workspaces

To load the same test data into a Free Edition workspace, copy tables from another workspace through files. This
works without any shared storage between the two.

### Before you start

- A personal access token and a SQL warehouse id in each workspace.
- A Unity Catalog volume in the target workspace, for example `main.staging.transfer`
  (`CREATE VOLUME main.staging.transfer`).
- Python 3 with `requests` and `pyarrow` on your workstation.

### Steps

1. **Export from the source workspace.** Run `SELECT * FROM` the table through the Statement Execution API with
   `disposition` `EXTERNAL_LINKS` and `format` `ARROW_STREAM`:

   ```bash
   curl -s -X POST "$SRC_HOST/api/2.0/sql/statements" -H "Authorization: Bearer $SRC_TOKEN" \
     -d '{"warehouse_id":"'"$SRC_WH"'","statement":"SELECT * FROM main.ops.flights",
          "disposition":"EXTERNAL_LINKS","format":"ARROW_STREAM","wait_timeout":"30s"}'
   ```

   Poll `GET /api/2.0/sql/statements/` plus the statement id until `status.state` is `SUCCEEDED`. The result lists
   chunks; each has an `external_link`. Get further chunks with `GET …/result/chunks/` plus the chunk index.
2. **Convert each chunk to Parquet.** Download every `external_link` (a pre-signed URL: send **no** `Authorization`
   header) and write it as Parquet:

   ```python
   import pyarrow as pa, pyarrow.parquet as pq, requests
   table = pa.ipc.open_stream(requests.get(link).content).read_all()
   pq.write_table(table, f"flights/part-{index:05}.parquet")
   ```

3. **Upload the files to the target volume** with the Files API:

   ```bash
   for f in flights/*.parquet; do
     curl -s -X PUT "$DST_HOST/api/2.0/fs/files/Volumes/main/staging/transfer/flights/$(basename "$f")?overwrite=true" \
       -H "Authorization: Bearer $DST_TOKEN" --data-binary @"$f"
   done
   ```

4. **Create the table in the target workspace** from the files:

   ```sql
   CREATE OR REPLACE TABLE main.ops.flights AS
   SELECT * FROM read_files('/Volumes/main/staging/transfer/flights/', format => 'parquet');
   ```

   For a table that must be Iceberg, add `USING ICEBERG`:

   ```sql
   CREATE OR REPLACE TABLE main.ops.flights USING ICEBERG AS
   SELECT * FROM read_files('/Volumes/main/staging/transfer/flights/', format => 'parquet');
   ```

5. **Check row counts** in both workspaces: `SELECT COUNT(*) FROM main.ops.flights`. They must match.
6. Delete the files from the volume when you're done.

> **Note:** column types come from the Arrow schema. Check `DESCRIBE TABLE` for decimals and timestamps, and add
> `CAST`s in step 4 if a type changed.

## What happens next

- In valuepulse, refresh the connection's metadata so the new tables show up.
- Run engine and Iceberg tests (Trino, Spark, DuckDB over the Iceberg REST catalog) against a paid workspace.

## Related

- [Environments](environments.md)
- [Connect a data source](../data-products/connect-a-data-source.md)

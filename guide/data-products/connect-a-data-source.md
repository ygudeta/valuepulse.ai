---
title: "Connect a data source"
description: "Add a connection to a warehouse, database or object store so valuepulse can read its tables."
---

A connection tells valuepulse how to reach one of your source systems. After you save it, valuepulse reads the system's catalog (databases, schemas, tables, columns) and keeps it up to date on a schedule.

## Before you start

- You need permission to create connections. If the **Add** button is missing on the **Connections** page, ask an admin.
- Have the connection details ready: host or account, database or project, and a user or service account that can read the data. Use a read-only account where you can.

## Supported platforms

| Platform | What you enter under **Resource** | **Authentication** |
| --- | --- | --- |
| Databricks | Host, Cluster ID, Catalog | Username & Password |
| Snowflake | Account, Warehouse, Database, Schema (optional), Role (optional) | Username & Password |
| Google BigQuery | Project ID, Dataset (optional), Region (optional, default US), Client ID (optional) | Service Account |
| PostgreSQL | Host, Port (default 5432), Database | Username & Password |
| MySQL | Host, Port (default 3306), Database | Username & Password |
| MS SQL | Host, Port (default 1433), Database | Username & Password |
| OracleDB | Host, Port (default 1521), Database, Service | Username & Password |
| Amazon S3 | Bucket, Region, Folder prefix (optional), Custom endpoint (optional) | Access key, or Server IAM role |
| Google Cloud Storage | Bucket, Project ID (optional), Folder prefix (optional) | Service Account, or Access key |
| Azure Data Lake Storage | Storage account, Container (file system), Folder prefix (optional) | Account key, SAS token, or Connection string |

For **Databricks**:

- **Host**: the workspace address, for example `adb-1234567890123456.7.azuredatabricks.net` (`https://` is added if you leave it out).
- **Cluster ID**: the ID of the SQL warehouse valuepulse runs queries on (shown in the warehouse's connection details in Databricks).
- **Catalog**: the Unity Catalog catalog to read.
- **Password**: a Databricks personal access token, not your account password. The **Username** field is required by the form but isn't used, so you can enter your Databricks user name or email.

## Steps

1. Click the gear icon, then **Connections**.
2. Click **Add**. The **Add Connection** form opens.
3. Leave **Enabled** on. If you turn it off, the connection stays private to you.
4. Enter a **Name**, for example `Snowflake · Acme Air operations`, and an optional **Description**.
5. Under **Schedule**, choose how often valuepulse refreshes the catalog: **How often** (**Hour**, **Day**, **Week**, **Month** or **Custom (cron)**), the time, and the **Time zone**. If you leave it empty, the refresh runs nightly at 2:00.
6. Pick the **Platform**.
7. Fill in the **Resource** fields for that platform (see the table above).
8. Under **Credentials**, choose the **Authentication** method and enter the credentials. Password, token, secret and key fields are hidden as you type.
9. Click **Test**. When the test passes you see "Testing succeeded. You can save!". If it fails, check the form and try again.
10. Click **Save**.

![Add Connection form with Snowflake selected and the Resource and Credentials sections filled in](../images/data-products/connect-a-data-source-1.webp)

## What happens next

- valuepulse starts a first metadata extraction straight away. You can follow it under **Settings** › **Jobs**.
- Later refreshes follow your schedule and pick up new and changed tables.
- The new connection appears in the list on the **Connections** page. Hover its options menu to open **Details**, **Repository** (the data items in this connection), **Permissions**, **Audit**, **PulseIQ**, **Explorer**, **Lineage**, **Edit** or **Delete**.
- Once tables are found, you can [browse and profile them](browse-and-profile-tables.md) and [query them in Explorer](query-data-in-explorer.md).

> **Note:** The **Composable engines** section further down the **Connections** page lets you add your own Trino, Apache Spark or DuckDB engine. Such an engine reads the Iceberg tables of your Databricks, Snowflake and BigQuery connections, and you can then pick it under **Where this query runs** in Explorer. Click **Add engine** to set one up. The privileges and settings each warehouse needs for this are in [Iceberg on Snowflake, Databricks and BigQuery: permissions and external access](iceberg-warehouse-permissions.md).

## Related

- [Browse and profile tables](browse-and-profile-tables.md)
- [Publish a data product](publish-a-data-product.md)
- [Iceberg on Snowflake, Databricks and BigQuery: permissions and external access](iceberg-warehouse-permissions.md)
- [Admin overview](../admin/index.md): who may create and share connections.
- [Troubleshooting](../troubleshooting.md)

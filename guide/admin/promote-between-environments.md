---
title: "Promote content between environments"
description: "Move dashboards and data products from a development environment to test or production with vpctl, safely and repeatably."
---

If your company runs more than one valuepulse environment (for example dev, test and prod), you can move **dashboards**, **data products** (assets and 360 products, with their ontology, semantic views and KPIs) and the **saved queries** they use from one to another. You do this with the `vpctl` command line, which calls the valuepulse promotion API. There is no promotion screen in the app.

## Before you start

- Get `vpctl` from your valuepulse contact. It is a single Python 3 script that uses only the standard library, so there is nothing else to install. It isn't available to download from the app.
- In each environment, create the target connections and sync their catalogs, so the same tables exist there.
- In each environment, [create an integration](create-an-integration.md) whose role can:
  - in the source: read the dashboards and data products you export;
  - in the target: create and update dashboards and data products. Applying needs all four of `bi:biBoardCreate`, `bi:biBoardUpdate`, `products:productCreate` and `products:productUpdate`.
- Put each environment's address in `vpctl.json`, and its integration credentials in environment variables, for example `VPCTL_DEV_CLIENT_ID`, `VPCTL_DEV_CLIENT_SECRET`, `VPCTL_PROD_CLIENT_ID` and `VPCTL_PROD_CLIENT_SECRET`.

```json
{
  "environments": {
    "dev":  { "url": "https://<dev-api-address>" },
    "prod": { "url": "https://<prod-api-address>" }
  }
}
```

## Why ids can't simply be copied

Every id is specific to its environment: connections, tables, products, saved queries and people all have different ids, and dashboard SQL contains database names. So `vpctl` exports a **bundle** of names instead of ids. In the target, valuepulse finds each item by name: connections by name, tables in the target catalog, products by kind and name, saved queries by name, people by email.

When names differ between environments, add a **mapping file** for the target:

```json
{
  "connections": { "Snowflake dev": "Snowflake prod" },
  "databases":   { "Snowflake dev": { "ACMEAIR_DEV": "ACMEAIR_PROD" } }
}
```

Database renames are also applied in the SQL text, where the name qualifies a table.

## Steps

1. Find what to promote. A dashboard's key is the id in its address (`/bi/<key>`). A data product's id isn't shown on the product itself: on the **Products** page, open the product's menu and select **Explorer**. The address then ends with `entity=` followed by the id (for example `entity=295`).
2. Export from the source:

   ```bash
   vpctl export --env dev --boards <dashboard key> --products <product id> -o bundles/ops-overview.json
   ```

   Separate several keys or ids with commas. The command reports how many dashboards, data products, saved queries and tables it wrote.
3. Optionally commit the bundle to Git and review the change in a pull request.
4. Plan against the target. This changes nothing:

   ```bash
   vpctl plan --env prod bundles/ops-overview.json --map mappings/prod.json
   ```

   Each line shows an item and what would happen: `+` create, `~` update, `=` unchanged, `!` error. Notes under an item explain warnings, for example a person who isn't in the target.
5. Fix any errors (usually a missing connection, table or mapping) and plan again.
6. Apply:

   ```bash
   vpctl apply --env prod bundles/ops-overview.json --map mappings/prod.json
   ```

   Apply runs the plan again first and refuses if it has any error, so nothing is promoted half-way.

`vpctl` exits with `0` when all is well, `1` when the plan or apply has errors, and `2` for usage or connection problems, so you can run it in CI: plan on pull requests, apply on merge.

## What happens next

- Items are written in order: asset products, 360 products, semantic views and KPIs, ontologies, saved queries, then dashboards.
- Running the same bundle again changes nothing (`unchanged`). To roll back, apply the previous bundle.
- A promoted ontology gets a new version and its history says "promoted". A certified dashboard or ontology must be certified again in the target.
- Every export and apply is in the [audit log](read-the-audit-log.md) as `promotion.export` and `promotion.apply`.

> **Note:** Some things are not promoted, by design, because people and groups differ between environments: sharing and grants, alerts and subscriptions, ontology automations, certifications, and KPI test results (KPIs are re-validated in the target). Set these up in the target after promoting.

## Use the API directly

`vpctl` is a thin client. With an integration's bearer token you can call the same endpoints: `POST /promotion/export` (body: `boards` and `products`), `POST /promotion/plan` and `POST /promotion/apply` (body: `bundle` and `mapping`). Apply returns `409` with the plan when the plan has errors.

## Related

- [Create an integration](create-an-integration.md)
- [Read the audit log](read-the-audit-log.md)
- [PulseBI](../pulsebi/index.md)
- [Data products](../data-products/index.md)

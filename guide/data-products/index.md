---
title: "Data products and Explorer overview"
description: "What data products, connections, tables and Explorer are, where to find them, and which task page to read."
---

Data products are the governed, business-ready view of your company's data. You connect a source system, browse and profile its tables, query them in Explorer, and publish the tables people should use as data products with owners, approvers, a glossary and a certification status.

## Where to find it

| What | Where |
| --- | --- |
| Data products | Click **Products** in the top bar (`/products`). |
| SQL workspace | Click **Explorer** in the top bar (`/explorer`). |
| Source systems | Click the gear icon, then **Settings** › **Connections** (`/connections`). |
| Search | The search box "Search data products, dashboards, tables…" in the top bar, or press Ctrl K (⌘ K on a Mac). |

![Products page with the card grid, search, filter, sort and Add button](../images/data-products/index-1.webp)

The **Products** page shows one card per product. Each card shows the product's domain, its type (**Asset** or **360**), its status (**Certified**, **Draft** or **Archived**) and its sensitivity. Use the search box, the filter (by **Type**, **Status**, **Sensitivity**, **Domains**, **Repository** and **Owners**) and the sort menu to narrow the list. Click a card, or **Details** on it, to open the product. Hover the **⋯** button on a card to see everything you can do with it.

> **Note:** What you see in the **⋯** menu depends on your access. For example, **Certify** only appears if you may certify the product, and **Explorer** only appears if you may query its data.

## Key ideas

| Term | Meaning |
| --- | --- |
| Connection | A saved link to a source system such as Snowflake, Databricks, Google BigQuery, PostgreSQL or Amazon S3. valuepulse reads its catalog (metadata) on a schedule. |
| Repository / table | A database, schema, table or view found in a connection. |
| Asset product | A data product built on one table. Shown as **Asset** ("Curated data resource"). |
| 360 product | A data product that joins several asset products into one view. Shown as **360** ("Complete unified view"). A 360 product also has an [ontology](../ontology/index.md). |
| Glossary | The product's business terms, rules and KPIs, in plain language. It can be certified separately. |
| Certified | The product has been reviewed and marked as trusted. |
| Sensitivity | **Internal**, **Confidential** or **Restricted**: who can find the product and how its data is given out. |

## Tasks

1. [Connect a data source](connect-a-data-source.md)
2. [Iceberg on Snowflake, Databricks and BigQuery: permissions and external access](iceberg-warehouse-permissions.md)
3. [Browse and profile tables](browse-and-profile-tables.md)
4. [Set up a table quality report](set-up-a-quality-report.md)
5. [Query data in Explorer](query-data-in-explorer.md)
6. [Save and reuse queries](save-and-reuse-queries.md)
7. [Work with large results in the grid](work-with-large-results.md)
8. [Publish a data product](publish-a-data-product.md)
9. [Add glossary terms and KPIs](add-glossary-terms-and-kpis.md)
10. [Edit semantics as YAML](edit-semantics-as-yaml.md)
11. [Certify a data product](certify-a-data-product.md)
12. [Trace lineage](trace-lineage.md)
13. [Find things with search](find-things-with-search.md)
14. [Grant access to a data product](grant-access-to-a-data-product.md)
15. [Request access to a data product](request-access-to-a-data-product.md)

## Related

- [Ontology overview](../ontology/index.md): entities, relationships, actions and automations on a 360 product.
- [PulseIQ overview](../pulseiq/index.md): ask questions about a data product in plain language.
- [PulseBI overview](../pulsebi/index.md): build dashboards on data products and saved queries.
- [Key concepts](../get-started/key-concepts.md)

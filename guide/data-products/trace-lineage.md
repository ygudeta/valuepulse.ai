---
title: "Trace lineage"
description: "See where a table or product's data comes from, where it goes, and how each column maps from source to target."
---

Lineage shows the tables a table is built from (sources), the tables built from it (targets), and what uses it downstream, such as dashboards and WorkIQ documents. Column lineage wires each column to the columns it comes from.

## Before you start

- You need the **View lineage** permission on the product, or lineage access on the connection.
- Lineage comes from the source system's own records: Unity Catalog for Databricks, Snowflake's lineage function for Snowflake, and the history of the queries that wrote each table for Google BigQuery. Databricks also records column lineage; for Snowflake and BigQuery, valuepulse works out column lineage from the SQL that built the table. Lineage refreshes with the connection's schedule. Other platforms (PostgreSQL, MySQL, MS SQL, OracleDB and object stores) don't provide lineage, so their tables show alone.

## Open lineage

Choose **Lineage** in the options menu of:

- **A table** (in Explorer's **Schema** panel or under a connection's **Repository**): lineage opens on that table.
- **A product** (its **⋯** menu on the **Products** page). For a 360 product, click **Choose asset** to pick which asset's table to center on.
- **A connection** (its options menu on **Settings** › **Connections**). Click **Choose repository** and pick a table.

![Lineage dialog for a product centered on the flights table with column lineage turned on](../images/data-products/trace-lineage-1.webp)

## Read the graph

- The table you opened is marked **Base**. Its sources sit on one side and its targets on the other.
- Click the **Sources** or **Targets** handle on a table to load the next level in that direction.
- Downstream items that aren't tables, such as a **Dashboard**, **Wiki page**, **Document**, **Spreadsheet**, **Presentation** or **PDF** built on the product or table, appear as linked items. Views and tables saved from Explorer appear as "Saved to the source as".
- Open **Options** to change the **Orientation** (**Horizontal** or **Vertical**), **Nodes gap**, **Ranks gap** and **Curvature**, or click **Export to image**.

## Follow a column

1. Turn on **Column lineage** in the header to draw every column-to-column mapping.
2. With it off, click a single column to wire just that field end to end.

Use this to answer questions like "which source column feeds `dep_delay` in the gold flight table?".

## Related

- [Browse and profile tables](browse-and-profile-tables.md)
- [Connect a data source](connect-a-data-source.md)
- [PulseBI overview](../pulsebi/index.md)

---
title: "Query data in Explorer"
description: "Open a SQL query on a data product or connection, get help from PulseIQ, run it and read the result."
---

Explorer is the SQL workspace. You write or generate SQL against a data product or a connection, run it on the source, and look at the result as a grid or a chart.

## Before you start

- To query a data product you need the **Query data** permission on it. If you can see a product but not query it, [request access](request-access-to-a-data-product.md).
- To query a connection directly you need query access to that connection.

## Open a query

You can start a query in three ways:

- **From a product:** on the **Products** page, hover a card's **⋯** menu and choose **Explorer**.
- **From a table:** in a table's options menu, choose **Explorer** (see [Browse and profile tables](browse-and-profile-tables.md)).
- **From Explorer:** click **Explorer** in the top bar, click **+** (**New query**) and pick under **New query on…**:
  - **Product**: a data product.
  - **Connection**: a connection.
  - **Saved**: one of your saved queries.
  - **Pinned**: reopen your pinned queries.

Each query opens in its own tab at the top of the editor. The **Schema** panel on the left lists the tables of the source. Drag a table or column into the editor to insert its name.

[//]: # "screenshot: /explorer — Explorer with the Schema panel, the SQL editor, a result grid and the PulseIQ panel on the right"

## Write and run SQL

1. Type your SQL in the editor. For example:

   ```sql
   SELECT origin, COUNT(*) AS flights, AVG(dep_delay) AS avg_dep_delay
   FROM flight
   WHERE flight_date >= DATE '2026-11-01'
   GROUP BY origin
   ORDER BY flights DESC
   ```

2. Optional: click **Format** (⇧⌥F) to tidy the SQL.
3. Check the chip next to the toolbar. It estimates what the query will read, for example "Reads up to 150K rows", or for BigQuery "Scans 13.2 MB" with a cost. Hover it for the tables involved and any warnings. Nothing has run yet.
4. Optional: open **Where this query runs** to choose the engine. **Compute pushdown** (the default) runs on the source's own compute. If your company added composable engines, you can pick one of them instead.
5. Choose how many rows to bring into the browser under **Limit** (1,000 to 2,000,000; default 100,000).
6. Click **Run** (Ctrl/⌘ Enter) to run the selection or the statement at the cursor. Click **Run all** (Ctrl/⌘ Shift Enter) to run every statement in order, stopping at the first error.

## Read the result

- **Results** shows the rows in the data grid. The footer shows the row count and the time it took. See [Work with large results in the grid](work-with-large-results.md) for sorting, filtering, grouping and calculated columns.
- **Visualization** shows the result as a chart. valuepulse picks a chart that fits the data (KPI tiles for one row, a line for dates, bars for categories). You can change the chart type, the x-axis, the measures and the series.
- **History** lists the queries you ran in this tab.
- **Export** downloads the result.
- To use the chart on a dashboard, open **Dashboard** and choose **Add this chart to a dashboard**. Under **Build a dashboard with PulseIQ**, choose **Add to existing** or **Create new board** (save the query first).

## Get help from PulseIQ

The **PulseIQ** panel on the right writes SQL for you ("Ask in plain words; get SQL you can run").

1. Click one of the starters, such as "Show the 10 most recent rows of flight" or "Which columns of flight have missing values?", or type your own question in the box ("Ask to generate or correct SQL queries..."). You can also dictate it with the microphone.
2. PulseIQ writes the SQL into the editor. Review it, then click **Run**.
3. If a query fails, the error shows below the editor with the statement, line and column. Click **Fix with PulseIQ** (or the **Fix** button) to have PulseIQ correct it. Use **Copy error** to share the error.

> **Note:** PulseIQ uses certified column and value meanings when it writes SQL, so the better the business context, the better the SQL. See [Browse and profile tables](browse-and-profile-tables.md) and [Add glossary terms and KPIs](add-glossary-terms-and-kpis.md).

## Related

- [Save and reuse queries](save-and-reuse-queries.md)
- [Work with large results in the grid](work-with-large-results.md)
- [PulseIQ overview](../pulseiq/index.md)
- [PulseBI overview](../pulsebi/index.md)

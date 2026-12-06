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

![Explorer with the Schema panel, the SQL editor, a result grid and the PulseIQ panel on the right](../images/data-products/query-data-in-explorer-1.webp)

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

The **PulseIQ · SQL** panel on the right writes SQL for you. **Ask PulseIQ** in the toolbar shows or hides it.

1. Click one of the starters, such as "Show the 10 most recent rows of flight" or "Which columns of flight have missing values?", or type your own question in the box ("Ask to generate or correct SQL queries..."). You can also dictate it with the microphone.
2. PulseIQ writes the SQL into the editor. Review it, then click **Run**.
3. If a query fails, the error shows below the editor with the statement, line and column. Click **Fix with PulseIQ** (or the **Fix** button) to have PulseIQ correct it; the panel opens if it was closed. Use **Copy error** to share the error.

> **Note:** PulseIQ uses certified column and value meanings when it writes SQL, so the better the business context, the better the SQL. See [Browse and profile tables](browse-and-profile-tables.md) and [Add glossary terms and KPIs](add-glossary-terms-and-kpis.md).

## The PulseIQ panel

[//]: # "Same text on every page that has an Ask PulseIQ panel: wiki, files, semantics YAML, Explorer"

Every editor has the same **Ask PulseIQ** button in its toolbar. It opens the PulseIQ panel on the right, titled **PulseIQ · *what you're editing*** (for example **PulseIQ · Co-author** or **PulseIQ · SQL**). The button stays highlighted while the panel is open; click it again, click **✕** or press **Esc** to close the panel.

- **Suggestions** show while you haven't asked anything yet. Click one to run it.
- Your requests are listed in the panel with a spinner while PulseIQ works, then a tick and a short summary, or the reason it didn't work.
- **Type** in the box at the bottom. **Enter** sends, **Shift+Enter** starts a new line.
- **Only the selected …** appears above the box while something is selected in the editor. Leave it on to change just the selection; click it to turn it off and ask about the whole thing.
- **Speak** instead of typing: click the microphone, talk, then click it again (or **✓**). Your words appear in the box so you can fix them before you send. The first time, your browser asks to use the microphone. Voice works in current Chrome, Edge and Safari, and in Firefox when your company has speech-to-text turned on for PulseIQ.
- **@** opens one list with two groups. **Data** lists the 360 and asset data products you can find; picking one adds it to the request so PulseIQ uses its data. **People** lists colleagues and teams; picking one writes **@Name** into your request, so PulseIQ can name them in what it writes. Use **↑**/**↓** to move, **Enter** or **Tab** to pick, **Esc** to close the list.

> **Note:** An @mention of a person in what PulseIQ writes is plain text. It doesn't notify the person. To notify someone about a file, add a comment that mentions them.

When the window is narrow, the panel floats over the right edge of the editor instead of squeezing it.

## Related

- [Save and reuse queries](save-and-reuse-queries.md)
- [Work with large results in the grid](work-with-large-results.md)
- [PulseIQ overview](../pulseiq/index.md)
- [PulseBI overview](../pulsebi/index.md)

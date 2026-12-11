---
title: "Work with large results in the grid"
description: "Load up to two million rows into Explorer's data grid, then sort, filter, group, add calculated columns and export them."
---

Explorer's result grid loads query results into your browser, so you can sort, filter, group and calculate on large results without re-running the query. It handles up to 2,000,000 rows.

## Before you start

- Open a query in Explorer (see [Query data in Explorer](query-data-in-explorer.md)).
- Large results take memory in your browser. Close other heavy tabs if you load more than a million rows.

## Load the rows

1. Open **Limit** in the query toolbar ("Most rows to bring into the browser") and choose 1,000, 10,000, 100,000, 1,000,000 or 2,000,000, or type a number under **Other**.
2. Click **Run**. The grid appears as soon as the first rows arrive and keeps loading ("loading more…").
3. The status at the right of the grid toolbar shows how many rows are shown, how many were loaded, and "capped at" when the limit cut the result.

> **Note:** When the result was capped, a **Use all rows (warehouse)** button appears. Turn it on to run every grid step in the warehouse, on all rows, not only the loaded ones. Click **Warehouse · all rows** to go back to the rows in the browser.

![Explorer data grid with a column menu open showing sort, filter, calculate and format options](../images/data-products/work-with-large-results-1.webp)

## Sort, search and filter

- Click a column header to sort it. Shift-click another header to sort ties by it ("then by").
- Type in **Search all columns** to find text anywhere in the result.
- Open a column's menu and choose **Filter**. Type a condition such as `>100`, `<5`, `10..20` or `=42` for numbers, or text to match, then click **Apply**. Or use **Pick values** to tick the values to keep. **Clear filter** removes it.
- Choose **Hide** in a column's menu to hide it. The toolbar shows how many columns are hidden; click it to show them again.

## Summarize and format

In a column's menu:

- **Calculate** adds a quick calculation: **% of total**, **Running total**, **Rank**, **Change vs previous**, **% change vs previous** or **Moving avg (3)**.
- **Summarize as** picks the total shown for the column: **Sum**, **Avg**, **Min**, **Max**, **Count**, **Distinct** or **Median**.
- **Format** sets **Automatic**, **Number**, **Currency ($)**, **Percent** or **Date**, and the number of decimals.
- Highlights: **Color scale**, **Data bars** or **Highlight when…**.
- **Display name** renames the column; **Change the type** casts it.
- **Details** shows the column's profile and data quality rules.

## Group rows

1. Click **Group** in the toolbar, or choose **Group by** in a column's menu.
2. Pick the column under **Group rows by**, and optionally **Then by…** for a second level.
3. Subtotals and a **Grand total** appear. Use **Expand all** and **Collapse all** to open or close the groups. Choose **Ungroup** to remove the grouping.

## Add columns

- **Calculated column:** click **Column** ("Add a calculated column") and write a formula such as `Delay hours = [dep_delay] / 60`. The formula bar suggests functions and shows a live preview.
- **Look up:** choose **Look up** in a column's menu to bring columns from another table that shares values with this one. Pick the table **From table**, check the **Match**, choose **Columns to bring**, and add them.
- **AI column:** choose **AI column** in a column's menu and say what the AI should do for each value, for example "Classify the cause of the disruption". Choose the answer type (**One of these categories**, **Short text**, **A number** or **Yes / no**), click **Try on 20 values** to check a **Sample**, then **Fill the column**.

## Keep or share the result

| Button | What it does |
| --- | --- |
| **Profile** | Column profiles: distribution, top values and blanks of each column. |
| **Apply to query** | Writes the grid's steps (formulas, filters, hidden columns, grouping) into the query's SQL, then runs it. |
| **Save to source** | Saves the result as a new view or table in the source system. Needs the **Repository Write Back (save results to the source as a view or table)** permission on the table. |
| **Save to WorkIQ** | Creates an Excel workbook in WorkIQ with these rows as a table. Enter a name and click **Save and open**. |
| **CSV** | Downloads the rows as a CSV file. |

## Related

- [Query data in Explorer](query-data-in-explorer.md)
- [Save and reuse queries](save-and-reuse-queries.md)
- [WorkIQ overview](../workiq/index.md)

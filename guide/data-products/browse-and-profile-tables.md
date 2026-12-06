---
title: "Browse and profile tables"
description: "Find a table in a connection, read its columns and meanings, preview its rows and see the profile of each column."
---

Every connection lists the databases, schemas, tables and views valuepulse found in it. For each table you can read what its columns mean, preview its rows and profile each column (distribution, top values, blanks).

## Before you start

- The table must belong to a [connection](connect-a-data-source.md) whose catalog has been read at least once.
- You need read access to the connection or to the table. Without it, the options below don't appear.

## Find a table

You can browse tables in two places:

- **In Explorer:** click **Explorer** in the top bar, open a query on a connection or product (see [Query data in Explorer](query-data-in-explorer.md)), and use the **Schema** panel on the left. Use **Search** at the top of the tree to filter by name. Each table shows its number of **Columns**.
- **From the connection:** click the gear icon, then **Connections**. Hover the connection's options menu and choose **Repository** ("Data items in this connection").

Hover a table in the tree and open its options menu. You see:

| Option | What it shows |
| --- | --- |
| **Details** | The table's description and every column with its description, **Classification**, **Tags**, **Rules & Props**. |
| **Preview** | The first rows of the table in the data grid. |
| **Semantics** | The measures, dimensions and relationships valuepulse derived for the table. |
| **Quality** | The table's quality report. See [Set up a table quality report](set-up-a-quality-report.md). |
| **Permissions**, **Audit** | Who has access, and who changed what. |
| **PulseIQ** | A chat about this table. |
| **Explorer** | A new query on this table. |
| **Lineage** | Where the table's data comes from and goes. See [Trace lineage](trace-lineage.md). |
| **Links**, **Products** | Related items and the data products built on the table. |

![Schema panel with a table's options menu open: Details, Preview, Semantics, Quality and more](../images/data-products/browse-and-profile-tables-1.webp)

## Read and improve column meanings

1. Choose **Details** in the table's options menu.
2. Read the table description at the top. To change it, click the pencil (**Edit**), change the text and click **Save**. To let the AI draft it, click **Generate**, check the draft, then click **Save all** or cancel.
3. Read the column list. Under each column's description you may see:
   - its **Rule of use**, marked **certified** when a person wrote it, or **AI draft**;
   - its values, with how many rows have each value. People certify what each value means, and PulseIQ uses certified meanings when it writes SQL.
4. If a banner says "%n% columns need a look", the AI is unsure, the data is sensitive, or the values contradict the type. Click **Show only these**, then **Confirm** the classifications that are right and edit the rest.

> **Note:** Confirmed classifications stay as they are when the catalog is refreshed.

## Profile the data

1. Choose **Preview** in the table's options menu. The first 100 rows open in the data grid.
2. Click **Profile** in the grid toolbar to see each column's distribution, top values and blanks.
3. To look at one column in depth, open the column's menu and choose **Details**. You see a **Summary** (empty values, distinct values, **Mean**, **Std dev**, **Percentiles** or text **Length**), the **Distribution** or **Top values**, the column's **Meaning**, and its **Data quality rules** with how many rows pass.

![Table Preview with the profile row showing each column's distribution](../images/data-products/browse-and-profile-tables-2.webp)

> **Note:** The preview profiles only the rows it loaded. To profile more rows, open the table in **Explorer** and raise the row **Limit** (see [Work with large results in the grid](work-with-large-results.md)).

## Related

- [Set up a table quality report](set-up-a-quality-report.md)
- [Query data in Explorer](query-data-in-explorer.md)
- [Publish a data product](publish-a-data-product.md)

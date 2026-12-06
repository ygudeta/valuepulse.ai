---
title: "Load data into a spreadsheet"
description: "Pull rows from a data product, catalog table or saved query into a WorkIQ spreadsheet, and save a sheet back to a database as a table."
---

A WorkIQ spreadsheet can load rows straight from your data. Each table goes into its own tab, and the table's lineage then shows this spreadsheet. You can also save a sheet back to a database.

## Before you start

- You need **Editor** access to the spreadsheet.
- You only see data products, tables and saved queries you are allowed to read.
- To save a sheet to a database, your company needs a database connection you can write to.

## Load data

1. Open a spreadsheet in WorkIQ.
2. Select **Data › Load from data source** (also under **Insert**).
3. In **Load from data source**, pick a tab:
   - **Data products**: select a product, for example **US Airline Operations 360**. Its tables are listed; each table goes into its own tab.
   - **Tables**: search catalog tables.
   - **Saved queries**: pick a query you saved in Explorer.
4. Choose how many rows to load from the row list (or **All rows (up to the sheet limit)**).
5. Select **Load**.

![Load from data source dialog on the Data products tab with a product's tables ticked](../images/workiq/load-data-into-a-sheet-1.webp)

## What happens next

- New tabs are added with the rows. If a table had more rows than you chose, the result says it was **capped at** that number.
- The data product or table now lists this file under **Built on this** in its lineage, and the file shows the source under **Built from** in its details.

## Save a sheet to a database

1. In the spreadsheet, select **Data › Save sheet to database** (also under **File**).
2. Pick the **Connection**, the **Sheet** and a **Table name** (letters, digits and underscores, as `schema.table`; `dataset.table` on BigQuery).
3. Select **Save to database**.

The first row becomes the header. Saving again replaces the table this file created. A table you didn't create from this file is never replaced.

## Related

- [Ask PulseIQ while you edit a file](ask-pulseiq-in-a-file.md)
- [See a file's details, sources and storage location](view-file-details-and-lineage.md)
- [Data products](../data-products/index.md)

---
title: "Publish a plan"
description: "Write a run's plan back to the source system, to an Iceberg table, or to an Excel workbook in WorkIQ."
---

Publishing puts an approved plan where people and systems use it: schedulers, ERPs and dashboards read it from a table, or colleagues open it as a workbook. Each published row carries the run, scenario, objective, who published it and when.

## Before you start

- The run must have finished as **Optimal** or **Best found in the time limit**.
- You need **Owner** or **Can run & edit** access to the scenario.
- To write to a table, you need the **Repository Write Back (save results to the source as a view or table)** permission (under **Repositories** in a role's permissions) on the source table the run read. Your company admin grants it (see [Admin](../admin/index.md)). Saving a workbook to WorkIQ doesn't need it.

## Steps

1. Open the run on the **Results** view.
2. Select **Publish** in the run header. The **Publish plan** dialog opens.
3. Under **1 How to publish**, choose a destination:
   - **Compute pushdown**: the source runs the SQL ("The source runs the SQL").
   - An engine, for example **Local Spark**: "Writes Iceberg via the catalog". Offered for lakehouse sources only.
   - **Excel in WorkIQ**: "Workbook in My Drive".
4. Under **2 What to publish**, pick the table, for example the flight decisions table. For a workbook, the heading is **Tables to include** and you can pick several.
5. Under **3 Where**, check the schema and name of the plan table. Names use letters, digits and _ only. If the table exists, it says "Exists: this run's rows are added to it".
6. Under **4 What it writes**, check the columns and the notes:
   - "Creates the plan table, then adds the rows." or "Appends to the existing plan table (same columns)."
   - "Publishing this run again replaces its rows; other runs stay as earlier versions." Some engines add each publish as a new version instead.
   - "Latest approved plan = the rows with the newest diq_published_at."
7. Review **Statement that runs** if you want. Use **Copy** to copy it.
8. Select **Publish n rows** (or **Save n rows as Excel** for WorkIQ).

[//]: # "screenshot: /decisioniq/:id/:scenario — Publish plan dialog with How to publish, What to publish, Where and What it writes"

## What happens next

- The dialog shows "n rows published" and where they were written. For a workbook it shows **Open in WorkIQ**; the file is in **My Drive › DecisionIQ** with a Summary sheet and one sheet per table.
- The run header shows **Published to `table`** with the row count. The **Run timeline** shows the same.
- On the **Runs** tab, the run gets a publish icon.
- **Published before** in the dialog lists earlier publishes of this run.

> **Note:** Publishing only adds rows to the plan table. No other table is changed.

## Related

- [Run a scenario and read the results](run-a-scenario.md)
- [WorkIQ](../workiq/index.md)
- [Data products](../data-products/index.md)

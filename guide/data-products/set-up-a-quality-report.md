---
title: "Set up a table quality report"
description: "Create a scheduled quality report that tells you whether a table can be used and what changed."
---

A quality report tells you, every day or week, whether a table can be used and what changed: row growth, the mix of each category, the shape of each number, blanks, duplicates, and the checks that matter. An AI note on top gives the bottom line.

## Before you start

- Find the table in Explorer's **Schema** panel or under the connection's **Repository** (see [Browse and profile tables](browse-and-profile-tables.md)).
- You need the **Repository Quality Profile Create** permission on the table (under **Repositories** in a role's permissions). It covers creating and editing the report, **Suggest checks**, **Test now** and **Run now**. Seeing the **Quality** tab needs **Repository Quality Read**.

## Steps

1. Open the table's options menu and choose **Quality**.
2. If the table has no report yet, you see "No quality report yet". Click **Create quality report**.
3. On the **Report** step:
   - Enter a **Name**.
   - Optionally fill in **What is it for?**, for example "Daily check that the fleet table is complete before the 8am ops review".
   - Under **Who reads it?**, pick an audience such as **Operations** or **Executive**. This sets the tone of the AI note.
4. Click **Next**. On the **Columns** step:
   - Click **Suggest checks**. The AI suggests checks from what each column is.
   - Turn **Report on this column** on or off for each column.
   - Add your own checks with **+ check…**. You can check that a column **is never blank**, **is unique**, **is within a range**, **is one of a list**, **matches a format**, **is recent**, or **exists in a lookup table**.
   - Click a check's level to switch it between blocking and warning.
   - Click **Test now** to run the checks on today's data. The summary shows how many checks fail.
5. Click **Next**. On the **Schedule** step:
   - Set **Runs** (how often the report is produced).
   - Choose **Keep reports for**: **6 months**, **13 months (year-over-year)**, **2 years** or **7 years (regulated data)**.
   - Choose **Keep charts for** (days).
   - Leave **Produce the first report now** on to get a report straight away.
6. Click **Save report**.

![Create quality report dialog on the Columns step with suggested checks](../images/data-products/set-up-a-quality-report-1.webp)

## What happens next

- The first report appears on the **Quality** tab in about a minute.
- The **Quality** tab shows the schedule ("next …"), the owner, and two views: **Trends** and **Reports**. Each report lists rows, how many values moved, and how many checks are failing. **Checks (latest run)** lists every check and its result.
- Use **Run now** to produce a report outside the schedule, and **Edit report** to change checks or schedule.

> **Note:** After the chart period, a report keeps its numbers (medians, ranges, value shares) but drops histograms. Failing rows are never stored in reports.

## Related

- [Browse and profile tables](browse-and-profile-tables.md)
- [Certify a data product](certify-a-data-product.md)

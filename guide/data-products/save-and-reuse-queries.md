---
title: "Save and reuse queries"
description: "Save an Explorer query, pin it, share a link to it and open it again later."
---

A query you write in Explorer lives only in its tab until you save it. Saved queries can be pinned, shared with a link, reopened from any Explorer session, and used as a source for PulseBI dashboards.

## Before you start

- Anyone who can open Explorer can save a new query. To change a query that is already saved, you need the **Query Save** permission on it (under **Explorer** in a role's permissions). The query's owner always has it.
- Have a query open in Explorer (see [Query data in Explorer](query-data-in-explorer.md)). An unsaved tab shows "Your query hasn't been saved yet. Please save it if you want to work on it or access it later." when you try to close it.

## Save a query

1. In the query's toolbar, click **Save** (Ctrl/⌘ S). The **Save query** dialog opens.
2. Enter a **Name**, for example `Daily flight performance by airport`, and an optional **Description**. Click **Auto** to let the AI fill both from the SQL.
3. Turn on **Pin query** if you want it to open each time you open Explorer.
4. Click **Save**.

![Save query dialog with Pin query, Name and Description](../images/data-products/save-and-reuse-queries-1.webp)

Once the query is saved, grid steps you add to the result (calculated columns, filters, hidden columns, grouping) are saved with it automatically and restored when you open it again. Steps you added before the first save are stored the next time you change the grid.

## Open a saved query

- In Explorer, switch the left panel from **Schema** to **Queries** to list your saved queries.
- Or open **Open tabs and saved queries** above the editor and type in **Search tabs and saved queries…**. The list shows **Open tabs** and **Saved queries**.
- Or click **+** (**New query**), then **Saved**, and pick the query. **Pinned** reopens all your pinned queries.
- Or search for it from anywhere with Ctrl/⌘ K (see [Find things with search](find-things-with-search.md)). Saved queries appear under **Queries**.

## Share a query

1. Save the query first.
2. Click **Share** ("Copy a link to this query"). The link is copied.
3. Send the link. People who have access to the query can open it.

To control who has access, open the query's options and choose **Permissions**. **Audit** shows who changed it.

## Delete a query

Open the query's options and choose **Delete**.

## Related

- [Query data in Explorer](query-data-in-explorer.md)
- [Work with large results in the grid](work-with-large-results.md)
- [PulseBI overview](../pulsebi/index.md): build a dashboard from a saved query.

---
title: "Refresh, trace or delete a dashboard"
description: "Refresh a dashboard's data, see the data products it is built on, read its audit history, and edit or delete it."
---

The **⋯** menu in a dashboard's header holds the actions for looking after it. Which items you see depends on your access.

## Before you start

- **Refresh**, **Lineage** and the downloads need view access.
- **Edit** needs edit access. **Delete** needs delete permission on the dashboard.
- **Permissions** and **Audit** need manage access (**Can manage**) or an admin role.

## Refresh the data

1. Open the dashboard.
2. Click **⋯** › **Refresh**. You see "*name* : Refreshed successfully!" and the refreshed time in the header updates.

Dashboards also refresh on the schedule set in the **Save** form. See [Create a dashboard with AI](create-a-dashboard-with-ai.md).

## See what the dashboard is built on

Click **⋯** › **Lineage**. The lineage view of the data product or asset the dashboard is built on opens, with the dashboard drawn alongside everything else built on it. If the dashboard has several sources, you pick which one to trace first. If no source is recorded, you see "No data products are recorded for this yet: lineage appears when content is built from a product, asset or table."

## Read the audit history

Click **⋯** › **Audit**. A panel opens with **Permissions** and **Audit** tabs. The **Audit** tab doesn't list a dashboard's activity yet; it shows no records.

## Review permission grants

Click **⋯** › **Permissions** to see each permission grant on the dashboard, with its status and expiry. For everyday sharing, use **Share** instead. See [Share a dashboard](share-a-dashboard.md).

## Edit the dashboard

Click **⋯** › **Edit**. The dashboard editor opens full screen. See [Add and edit widgets](add-and-edit-widgets.md).

## Delete a dashboard

1. Click **⋯** › **Delete** in the dashboard's header, or on its card in the PulseBI list.
2. Confirm. The dashboard is deleted and you return to the PulseBI page.

> **Note:** Deleting a dashboard can't be undone. Its email subscriptions and KPI alerts stop: each is paused the next time it's due, because the dashboard can no longer be opened. Tell the people who subscribe to it first.

[//]: # "screenshot: /bi/:id — the dashboard ⋯ menu with Permissions, Audit, Lineage, Refresh, Share, downloads, Edit and Delete"

## Related

- [Share a dashboard](share-a-dashboard.md)
- [Export a dashboard](export-a-dashboard.md)
- [Find and open a dashboard](find-a-dashboard.md)

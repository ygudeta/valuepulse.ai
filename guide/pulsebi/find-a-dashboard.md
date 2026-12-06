---
title: "Find and open a dashboard"
description: "Browse, search, filter and star dashboards on the PulseBI page, then open one."
---

The PulseBI page lists every dashboard you can open. Use the scope tabs, search and chips to find the one you need.

## Before you start

You need a role that can list dashboards. You see only dashboards you own, dashboards shared with you, and dashboards open to everyone at your company.

## Steps

1. Click **PulseBI** in the top bar.
2. To reopen something you used lately, click a dashboard under **Recently viewed**.
3. Pick a scope tab:
   - **Recent**: every dashboard you can see.
   - **Mine**: dashboards you own.
   - **Shared with me**: dashboards owned by someone else.
   - **Favorites**: dashboards you starred.
   - **Certified**: dashboards marked as the governed version.
   - **Needs review**: dashboards with an open certification request, or that changed after they were certified. This tab only appears when there is something to review.
4. Type in **Find a dashboard** to filter by name.
5. Optional: narrow the list further.
   - Click **Has data warnings** to see only dashboards with data warnings.
   - Click an audience chip (after **For**) or a data product chip.
6. Switch between **Grid** and **List** with the toggle on the right. valuepulse remembers your choice.
7. Click a dashboard to open it.

![PulseBI list view with the Name, Headline, Status, Owner and Updated columns](../images/pulsebi/find-a-dashboard-1.webp)

## Star a dashboard

Click the star on a dashboard's card or row (**Star**). Starred dashboards appear on the **Favorites** tab.

## Sort the list

Use the sort button in the page header to sort by **Name**, **Refresh**, **Widgets**, **Created** or **Status**.

## What the cards show

- **Headline**: the dashboard's top number, with its change against the previous period. The change is green when it moves in the good direction.
- **Status**: **Certified**, **Changed since certified**, **Review requested** or **Draft**, plus a data warnings count when there are any.
- **For**: the audience the dashboard was built for, when the AI recorded one.
- The number of pages (**tabs**) and **Widgets**.

## Layout sketch or picture

Each card shows one of two previews:

- **Layout sketch** (the default): the first page's widgets drawn as shapes (numbers, bars, lines, maps, tables), in the dashboard's colours. A sketch contains no data, so every card can show one.
- **Picture**: a small screenshot of the dashboard. A picture contains the dashboard's numbers, so valuepulse shows it only when all of these are true:
  - You can open the dashboard.
  - None of its sources is a Restricted, Confidential or PII data product, or a product shared only with specific people.
  - None of the tables it reads holds columns classified as PII, health data (PHI), card data (PCI) or Restricted, and no table has its own access grants.
  - Every source is a data product or a table. A dashboard built on a saved query keeps the sketch, because valuepulse can't check which tables the query reads.
  - The picture is up to date. When the dashboard's data refreshes (on its schedule or with **Refresh**) or someone edits it, the old picture is hidden and the card shows the sketch until a new picture is taken.

The check runs each time the list loads, so if a data product is marked Restricted later, its dashboards' pictures disappear straight away.

If a dashboard only has a picture for one theme (light or dark), that picture is used in both themes.

New pictures are taken in the browser of someone who can edit the dashboard. This happens quietly when they open it and the picture is missing or out of date. They can also take one on purpose. See [Update a dashboard's picture](manage-a-dashboard.md#update-a-dashboards-picture).

[//]: # "screenshot: /bi — grid with one card showing a picture and others showing layout sketches"

## Card menu

Hover over a card to open its **⋯** menu, with actions such as **Share**, **Edit** and **Delete**. See [Refresh, trace or delete a dashboard](manage-a-dashboard.md).

> **Note:** If a dashboard appears in the list but doesn't open, you can see it exists but don't have permission to view its details. Ask its owner to share it with you.

## Related

- [Use filters and explore a dashboard](explore-a-dashboard.md)
- [Create a dashboard with AI](create-a-dashboard-with-ai.md)
- [Certify a dashboard](certify-a-dashboard.md)

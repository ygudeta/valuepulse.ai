---
title: "PulseBI overview"
description: "What PulseBI is, where to find it, and which task page to read for building, reading, sharing and delivering dashboards."
---

PulseBI is where you build and read dashboards (boards) on your company's data products, tables and saved queries. You can describe a dashboard and let the AI build it, build one widget by hand, or rebuild an existing Power BI or Tableau dashboard on your own data.

## Where to find it

Click **PulseBI** in the top bar. The dashboards page opens at `/bi`. Each dashboard opens at `/bi/<id>`.

[//]: # "screenshot: /bi — PulseBI dashboards page with Recently viewed, the scope tabs and the grid of dashboard cards"

The dashboards page shows:

- **Recently viewed**: up to four dashboards you opened last.
- Scope tabs with counts: **Recent**, **Mine**, **Shared with me**, **Favorites**, **Certified**, and **Needs review** (only when a dashboard is waiting for review or changed after it was certified).
- A **Find a dashboard** search box, a **Has data warnings** chip, and a **Grid** / **List** toggle.
- Chips that narrow the list by audience (**For** …) or by data product, when your dashboards have more than one.
- A card per dashboard with a sketch of its layout (or a picture of the dashboard, when its data allows it), its headline number and change, its trust status (**Certified**, **Draft**, **Review requested** or **Changed since certified**), its owner and when it was last updated.

> **Note:** If you don't see **PulseBI** in the top bar, your role doesn't include access to dashboards. Ask an admin to grant the **BI Boards List** permission (under **BI**) in **Settings** › **Access Management**. Opening a dashboard also needs **BI Board Details Read**.

## Key ideas

| Term | Meaning |
| --- | --- |
| Board / dashboard | A canvas of widgets built on one or more data sources. The UI says "dashboard". |
| Source | A data product, a table from a connection (repository), or a saved query the board reads from. |
| Widget | One KPI card, chart, map, table or text block on the board. |
| Page | A tab of the board. A board can have one page (**Overview**) or several. |
| Filter | A control in the filter bar. It applies to all pages or to one page. |
| Live / Extract | A live board queries the source when it opens. An extract board opens with the data from its last scheduled refresh. |

For the terms used across valuepulse, see [key concepts](../get-started/key-concepts.md).

## Tasks

Build a dashboard:

- [Find and open a dashboard](find-a-dashboard.md)
- [Create a dashboard with AI](create-a-dashboard-with-ai.md)
- [Rebuild a Power BI, Tableau or screenshot dashboard](migrate-a-dashboard.md)
- [Add a chat answer or Explorer chart to a dashboard](add-a-chat-answer-to-a-dashboard.md)

Edit widgets:

- [Add and edit widgets](add-and-edit-widgets.md)
- [Choose a chart type](choose-a-chart-type.md)
- [Add a map](add-a-map.md)
- [Create a calculated field](create-a-calculated-field.md)
- [Add quick calculations, trend lines and forecasts](add-quick-calculations-and-analytics.md)
- [Add a what-if parameter](add-a-what-if-parameter.md)
- [Change chart colours](change-chart-colours.md)
- [Organize pages, filters and click actions](organize-pages-and-filters.md)

Read and deliver a dashboard:

- [Use filters and explore a dashboard](explore-a-dashboard.md)
- [Share a dashboard](share-a-dashboard.md)
- [Certify a dashboard](certify-a-dashboard.md)
- [Subscribe people to a dashboard by email](subscribe-to-a-dashboard.md)
- [Set a KPI alert](set-a-kpi-alert.md)
- [Export a dashboard](export-a-dashboard.md)
- [Refresh, trace or delete a dashboard](manage-a-dashboard.md)

## Related

- [PulseIQ](../pulseiq/index.md): ask questions in chat, then add the answer to a dashboard.
- [Data products](../data-products/index.md): the governed sources most dashboards are built on.
- [WorkIQ](../workiq/index.md): dashboard exports use the same slide format as WorkIQ decks.
- [Troubleshooting](../troubleshooting.md)

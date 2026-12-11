---
title: "Add a chat answer or Explorer chart to a dashboard"
description: "Put the charts from a PulseIQ answer or an Explorer query on a new dashboard or a new page of an existing one."
---

When PulseIQ answers a question with charts, you can add them to a dashboard. The widgets keep their query, so the dashboard refreshes them like any other widget and no one has to ask the question again. You can do the same with the chart on Explorer's **Visualization** tab.

## Before you start

- You need a role that can create dashboards.
- To add to an existing dashboard, you need permission to edit it.

## Add a PulseIQ answer

1. In **PulseIQ**, ask a question about a data product and wait for the answer with its charts. See [PulseIQ](../pulseiq/index.md).
2. Under the answer, click **Add to dashboard**. The button appears only when the answer has charts or tables.
3. In the **Add to dashboard** dialog, tick the visuals to add. The answer's main charts are ticked for you.
4. Choose where they go:
   - **New dashboard**: type a **Dashboard name**. It starts with the answer's title.
   - **Existing dashboard**: use **Search dashboards** to find one and click it, then type a **Page name**. The visuals are added as a new page so the dashboard's current layout stays as it is.
5. Click **Add widgets** (the button shows how many are ticked).
6. When you see "Added to *dashboard* · *n* widgets", click **Open dashboard**.

[//]: # "screenshot: / — PulseIQ answer with the Add to dashboard dialog open, two visuals ticked and Existing dashboard selected"

## Add an Explorer chart

1. In **Explorer**, run a query and open its **Visualization** tab to check the chart.
2. Open the **Dashboard** menu in the query toolbar and choose **Add this chart to a dashboard**.
3. Continue from step 3 above.

If you never opened the **Visualization** tab, PulseBI picks a chart for you. If the query has no result yet, you see "Run the query first: the chart comes from its result."

## What happens next

- The new widgets run their saved SQL when the dashboard opens or refreshes.
- You can edit them like any other widget. See [Add and edit widgets](add-and-edit-widgets.md).

## Related

- [Create a dashboard with AI](create-a-dashboard-with-ai.md)
- [PulseIQ](../pulseiq/index.md)

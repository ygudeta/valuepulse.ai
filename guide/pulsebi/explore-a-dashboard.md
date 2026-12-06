---
title: "Use filters and explore a dashboard"
description: "Filter a dashboard, click charts to drill in, change date levels, check where the numbers come from, and present it as a story."
---

When you open a dashboard, its widgets load live data from the source. You can filter it, click a chart to filter by a value, switch a chart's date level, and present it one chart at a time.

## Before you start

You need permission to view the dashboard. See [Find and open a dashboard](find-a-dashboard.md).

## Read the header

The header of an open dashboard shows:

- The trust badge: **Certified**, **Changed since certified**, **Review requested** or **Not certified**. Click it to see the checks behind it, who signed it off, **Data as of** and **Sources**. See [Certify a dashboard](certify-a-dashboard.md).
- **Present**: show the dashboard as a story.
- The number of **Widgets**.
- How the data loaded:
  - **Live** · *n/n* · *seconds*: every widget queried the source just now. Hover over it for the rows and size streamed.
  - **Extract** · *when*: the dashboard shows the data from its last scheduled refresh. Click it to query the source now.
- When the dashboard was last refreshed.
- The **⋯** menu with **Share**, **Alerts & subscriptions**, the downloads and more.

![Dashboard header with the trust badge, Present, the widget count, the Live chip and the ⋯ menu, above the filter bar](../images/pulsebi/explore-a-dashboard-1.webp)

## Switch pages

Click a page tab under the header. The page is kept in the address (`?page=`), so a link you copy opens the same page.

## Filter the dashboard

1. Click a filter in the **Filter** bar. Filters that apply only to the page you're on appear after **This page**.
2. Set the filter:
   - A list: tick values, or use **Search values**, **Select all**, **Clear** or **Only** (to keep just one value). The chip shows "*n* of *total* selected".
   - Dates: pick a quick range (**Last 7 days**, **Last 30 days**, **Last 90 days**, **Month to date**, **Last month**, **Quarter to date**, **Year to date**, **Last 12 months**, **All time**) or a **Custom range** with **From** and **To**. Quick ranges count back from the latest date in the data.
   - Numbers: type a **Min** and **Max**.
3. The widgets reload with the filter applied in the database.
4. To clear one filter, click the **×** on its chip (**Clear this filter**). To clear all, click **Reset all**.

## Click a chart to filter

Click a bar, slice or cell to filter the whole dashboard by that value. Click the same value again to clear it. The value also shows as a chip in the filter bar.

Depending on how the chart is set up, a click can instead open another page or a link. See [Organize pages, filters and click actions](organize-pages-and-filters.md).

## Read a chart

- Hover over a mark to see its values. The tooltip also lists the same category's values from other widgets under **Elsewhere on this board**.
- Under each chart, a status line shows the number of marks and the **Total** (or **Avg**, for rates) of its first measure, so you can check it against a number you know.
- A KPI card shows the change against the previous period, for example "▲ 2.1 pts vs previous 30 days", in green or red depending on whether the change is good. If the card has a goal, it shows **Goal met** or progress to the goal.
- Some charts show a one-line finding written by the AI above them, and the dashboard can open with **key findings** at the top.

## Change a chart's date level

On a time chart, click a chip beside its status line: **Auto**, **Day**, **Week**, **Month**, **Quarter** or **Year**. Only levels the data supports are offered.

## Move a what-if slider

If the dashboard has what-if parameters, sliders appear under the filter bar. Drag one to see the effect on the charts tied to it. See [Add a what-if parameter](add-a-what-if-parameter.md).

## Expand or ask about a widget

- Hover over a widget and click **Maximize** to see it full screen; click **Minimize** to go back. KPI cards don't expand.
- Hover over a widget's **⋯** menu and choose **PulseIQ** to ask questions about that chart. PulseIQ suggests questions to start. You need **Can view & ask AI** access or higher.
- From the same menu, choose **Image** to download the widget as a picture, or **Print**.

## Present the dashboard

1. Click **Present** in the header. The dashboard shows one chart per slide, with **The numbers** behind it.
2. Use the arrow keys, Space or Page Up/Page Down to move between slides.
3. Press Esc or click **Close (Esc)** to go back.

## Related

- [Export a dashboard](export-a-dashboard.md)
- [Subscribe people to a dashboard by email](subscribe-to-a-dashboard.md)
- [PulseIQ](../pulseiq/index.md)

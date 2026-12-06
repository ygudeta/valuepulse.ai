---
title: "Organize pages, filters and click actions"
description: "Split a dashboard into pages, decide which pages each filter applies to, and choose what happens when a reader clicks a chart."
---

A dashboard can have several pages (tabs), one per business area. Filters can apply to every page or to one page. Each chart can filter the dashboard, open another page or open a link when a reader clicks it.

## Before you start

You need permission to edit the dashboard. Open it in the editor (**⋯** › **Edit**).

## Add and arrange pages

1. Click **Add page** at the end of the page tabs above the canvas. A dashboard with one page calls it **Overview**; new pages are named **Page 2**, **Page 3** and so on.
2. To rename a page, double-click its tab (**Double-click to rename**), or open **Page options** on the tab and choose **Rename**.
3. To reorder pages, open **Page options** and choose **Move left** or **Move right**.
4. To delete a page, open **Page options** and choose **Delete page**. You are asked to confirm, for example "Delete the page "Network" and its 4 widgets?".
5. To move a widget to another page, select it, open the **Model** tab and change **Page** under **Widget**.
6. Save the dashboard.

You can also ask the AI in the **Vibe** tab for "a page per area"; the **A page per area** starter does this.

![Editor page tabs with the Page options menu open: Rename, Move left, Move right, Delete page](../images/pulsebi/organize-pages-and-filters-1.webp)

## Set where a filter applies

Filters are created by the AI when it builds the dashboard. To get a new one, ask for it in the **Vibe** tab, for example *"Add a filter for aircraft type"*. There is no control to add a filter by hand.

On a dashboard with several pages, the editor shows the filters in a **Filters** row above the canvas. Each filter shows **All pages** or **This page**.

1. Click a filter.
2. Choose **All pages** to apply it everywhere, or **Only this page** to apply it to the page you are on.
3. To delete a filter, choose **Remove filter**. The AI won't add it back on the next change.
4. Save the dashboard.

## Choose what a click does

For each chart (not pie, donut, gauge or sunburst):

1. Select the chart and open the **Model** tab.
2. Under **Display**, set **On click**:
   - **Filter the board** (default): clicking a bar, point or cell filters the whole dashboard by that value, through the dashboard's filter for that field.
   - **Go to page**: opens another page of the dashboard. Pick the page in the second list. Only shown when the dashboard has more than one page.
   - **Open a link**: opens a web address. Type it in the box; `{value}` is replaced by what was clicked.
   - **Nothing**.
3. Save the dashboard.

> **Note:** **Filter the board** works only when the dashboard has a filter for the clicked field. Otherwise readers see "There's no dashboard filter for *field* yet, so this click can't filter the board."

## Related

- [Use filters and explore a dashboard](explore-a-dashboard.md)
- [Create a dashboard with AI](create-a-dashboard-with-ai.md)
- [Add and edit widgets](add-and-edit-widgets.md)

---
title: "Add and edit widgets"
description: "Add a KPI card, chart, table or text block to a dashboard by hand, set its data and display, and change it with AI."
---

Every KPI card, chart, map, table and text block on a dashboard is a widget. You add widgets by dragging them onto the canvas and set them up in the **Model** tab of the dashboard editor.

## Before you start

- You need permission to edit the dashboard (**Can edit** or higher, or you are the owner).
- The dashboard needs at least one source. The **Widget** and **Save** buttons stay disabled until you add one under **Data sources** in the **Vibe** tab.

## Open the editor

- For a new dashboard: on the PulseBI page, click **New dashboard**.
- For a saved dashboard: open it, click **⋯** in the header, then **Edit**.

## Add a widget

1. Drag **Widget** from the toolbar above the canvas and drop it where you want it. A **New widget** appears and the left panel switches to the **Model** tab.
2. Under **Widget**, enter a **Name**. If the dashboard has several pages, choose its **Page**. Add a **Description** if you like.
3. Under **Visualization**, click a chart type. See [Choose a chart type](choose-a-chart-type.md).
4. Under **Data**, choose the **Semantic** dataset to read from. Datasets with no rows are listed under **Empty (0 rows)**.
5. Fill the field slots. Their names change with the chart type: **X axis** and **Y axis** for bar and line charts, **Metrics** for a KPI, **Column** for a table, **Angle** for a pie or donut, **Size** for a scatter. Click **Add** under a slot and pick from:
   - **Suggested**: fields that fit the slot.
   - **Calculated fields**: formulas saved on this dashboard, and **New calculated field…** (see [Create a calculated field](create-a-calculated-field.md)).
   - **Columns**, **Measures** and **Dimensions** from the dataset.
6. Click **Apply** at the bottom of the panel. The widget runs its query and draws.
7. Click **Save** in the toolbar, then **Save** in the form, to keep your changes.

![Editor Model tab with the Visualization tiles and the Data section for a bar chart](../images/pulsebi/add-and-edit-widgets-1.webp)

> **Note:** Changes under **Data** (chart type, dataset and fields) re-run the query and need **Apply**. Changes under **Display**, **Marks** and **Colors** redraw at once.

## Edit a widget

1. In the editor, click the widget on the canvas, then open the **Model** tab. Or hover over the widget's **⋯** menu and choose **Modify**.
2. Change what you need, then click **Apply**.
3. Click **Save**, then **Save** in the form.

To move a widget, drag it by the move handle in its header (**Drag to move**). Drag its corner to resize it.

To delete a widget, open its **⋯** menu and choose **Remove**. To delete every widget, click the bin icon next to the close button (**Remove all widgets**), then **Yes remove**.

## Display options

The **Display** section depends on the chart type:

| Option | What it does |
| --- | --- |
| **Data labels** | Show values on the marks. |
| **Legend** | **Auto**, **Bottom** or **Hidden**. |
| **Sort** | **Auto**, **Largest first**, **Smallest first** or **A → Z** (categories only). |
| **Show** | **All** or **Top 5**, **Top 10**, **Top 15**, **Top 20**. |
| **Number format** | **Auto**, **1,234**, **%**, **$** or **1.2K**. |
| **Decimals** | **Auto**, **0**, **0.0** or **0.00**. |
| **Good when** | **Higher** or **Lower**: which direction is good, for colouring. |
| **Goal** / **Goal line** | A target value. A KPI card shows progress to it; a chart draws a line with an optional label. |
| **Compare with previous period** | KPI cards: show the change against the previous period. |
| **Icon** | KPI cards: the symbol in the corner. |
| **Show the AI insight** | Show or hide the one-line finding the AI wrote above the chart. |

Bar, line, area and combo charts also have **Calculation**, **Analytics**, **Trend line**, **Forecast**, **Reference line** and **What-if**. See [Add quick calculations, trend lines and forecasts](add-quick-calculations-and-analytics.md).

The **Marks** section sets mark **Size**, **Shape**, **Line** style (**Auto**, **Smooth**, **Straight**, **Step**), **Bar ends** (**Rounded** or **Square**) and **Opacity**. Click **Reset marks** to go back to the defaults.

## Split a chart by colour

To draw one bar or line per value of a field, add a breakdown field to **Split by (colour)**. Remove it to go back to a single colour.

## Change a widget with AI

1. Select the widget and open the **Model** tab.
2. Under **Ask AI to change this widget**, type what you want, for example *"Show it by month"*, *"Only the top 10 airports"* or *"Split by aircraft type"*.
3. Click **Apply with AI** (the **Apply** button changes name when the box has text), or press ⌘/Ctrl + Enter.

## See or change the SQL

Click **Query** at the bottom of the **Model** tab to open the widget's SQL. Run it to see the result, edit it, then click **Use** to apply it to the widget.

## See how a number is calculated

The **How it's calculated** section lists each metric in the widget with its business definition. A metric with no definition shows "No definition yet. Add it to the glossary so everyone uses the same formula."

## Add a text block

Choose the **HTML** tile under **Visualization** for a text widget. Click inside it on the canvas to write a heading, notes or definitions. Add links and images from its toolbar.

## Related

- [Choose a chart type](choose-a-chart-type.md)
- [Add a map](add-a-map.md)
- [Change chart colours](change-chart-colours.md)
- [Organize pages, filters and click actions](organize-pages-and-filters.md)

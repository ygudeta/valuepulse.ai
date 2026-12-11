---
title: "Add quick calculations, trend lines and forecasts"
description: "Turn a chart into a running total or percent of total, and add average lines, bands, trend lines, forecasts and reference lines."
---

Bar, line, area and combo charts have analytics options in the **Display** section of the widget editor. They redraw the chart at once, without running the query again.

## Before you start

- You need permission to edit the dashboard.
- The widget must be a **Bar**, **Line**, **Area** or **Combo** chart.
- **Date level** and **Forecast** appear only when the chart's first axis is a date.

## Steps

1. Open the dashboard in the editor (**⋯** › **Edit**), select the chart, and open the **Model** tab. Or hover over the chart's **⋯** menu and choose **Modify**.
2. Scroll to **Display** and set the options you need (see the sections below). The chart redraws as you change them.
3. Click **Save** in the toolbar, then **Save** in the form.

![Display section with Trend line set to Linear and Forecast set to 3 periods ahead, and the chart with the dashed forecast](../images/pulsebi/add-quick-calculations-and-analytics-1.webp)

## Quick calculation

**Calculation** changes what the measure shows:

| Option | Shows |
| --- | --- |
| **None** | The values as queried. |
| **Running total** | The sum so far along the axis. |
| **Percent of total** | Each value as a share of the total. |
| **Difference** | The change from the previous value. |
| **Percent difference** | The change from the previous value, in percent. |
| **Moving average (3)** | The average of each value and the two before it. |
| **Rank** | The position of each value. |
| **Index (first = 100)** | Each value relative to the first, with the first set to 100. |

## Analytics lines and bands

Under **Analytics**, tick any of:

- **Average**: a line at the average value.
- **Median**: a line at the median value.
- **Middle 50% band**: a shaded band between the lower and upper quartile.
- **Min–max band**: a shaded band from the lowest to the highest value.

## Trend line

Under **Trend line**, choose **None**, **Linear** or **Exponential**.

## Date level

When the axis is a date, **Date level** groups it: **As queried**, **Day**, **Week**, **Month**, **Quarter** or **Year**.

Readers can also switch the date level on the dashboard itself with the chips beside the chart's status line.

## Forecast

When the axis is a date, **Forecast** extends the chart: **None**, **3 periods ahead**, **6 periods ahead** or **12 periods ahead**. The forecast uses exponential smoothing (Holt's method) and draws as a dashed line. It needs at least six points of history; with fewer, no forecast is drawn.

## Reference line

Use **Reference line** to draw a fixed line, such as a target:

1. Keep **A value** selected and type the number. Or pick **Parameter:** *name* to tie the line to a what-if parameter, so it moves with the slider.
2. Optional: type a **Label**.

For a simple target line on any bar, line, area, combo or scatter chart, you can also use **Goal line**.

## Related

- [Add a what-if parameter](add-a-what-if-parameter.md)
- [Create a calculated field](create-a-calculated-field.md)
- [Add and edit widgets](add-and-edit-widgets.md)

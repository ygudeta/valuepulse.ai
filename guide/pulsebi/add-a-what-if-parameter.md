---
title: "Add a what-if parameter"
description: "Add a slider to a dashboard so readers can see what a chart would look like if a measure changed by a chosen amount."
---

A what-if parameter is a slider at the top of the dashboard. A chart tied to it draws an extra dashed series, for example "What if revenue grew 10%?". Moving the slider redraws the chart in the browser without running the query again.

## Before you start

- You need permission to edit the dashboard.
- What-if works on **Bar**, **Line**, **Area** and **Combo** charts.

## Steps

1. Open the dashboard in the editor (**⋯** › **Edit**), select the chart, and open the **Model** tab.
2. Under **Display**, open the **What-if** list and choose **New parameter…**. PulseBI adds a parameter called **Growth %** that starts at 10, runs from -50 to 50, in steps of 5.
3. Set how the parameter changes the measure:
   - **+%**: grow or shrink by a percentage.
   - **×**: multiply by the value.
   - **+**: add the value.
4. Edit the parameter's **Name**, **Start**, **Min**, **Max** and **Step** in the fields under the list.
5. Click **Save** in the toolbar, then **Save** in the form.

To tie another chart to the same parameter, select that chart and pick the parameter by name in its **What-if** list.

![What-if parameter Growth % set on a line chart in the editor, with the dashed what-if series](../images/pulsebi/add-a-what-if-parameter-1.webp)

## Use the slider

On the saved dashboard, each parameter shows as a slider under the filter bar with its name and current value. Drag it; the charts tied to it redraw when you let go.

The slider value is yours alone. It isn't saved to the dashboard, doesn't change what other people see, and goes back to the start value when you reload the page.

## Draw a line at the parameter value

To draw a horizontal line that follows the slider, set **Reference line** to **Parameter:** *name*. See [Add quick calculations, trend lines and forecasts](add-quick-calculations-and-analytics.md).

## Remove a what-if

Select the chart and set **What-if** to **None**.

## Related

- [Add quick calculations, trend lines and forecasts](add-quick-calculations-and-analytics.md)
- [Use filters and explore a dashboard](explore-a-dashboard.md)

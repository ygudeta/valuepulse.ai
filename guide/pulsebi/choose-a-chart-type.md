---
title: "Choose a chart type"
description: "Pick the right visualization for a widget, see what each chart type needs, and let PulseBI suggest the best fit."
---

The **Visualization** section of the widget editor shows the chart types as tiles. PulseBI marks the types that suit your data and warns you when a type would mislead.

## Steps

1. In the dashboard editor, select the widget and open the **Model** tab.
2. Under **Visualization**, look at the tiles. The common types show first: **KPI**, **Bar**, **Line**, **Area**, **Combo**, **Donut**, **Table** and **Point map**. Click **More charts** to see every type.
3. Hover over a tile to see what it needs, for example "**Line** needs a date (or ordered field) + 1-3 measures".
4. Click a tile to switch the widget to that type. A tile marked **Best fit** suits your data best. Click **Choose for me** to switch to the best fit in one click.
5. Fill the field slots under **Data**, then click **Apply**.

![Visualization tiles with Bar marked Best fit and the line saying what Bar needs](../images/pulsebi/choose-a-chart-type-1.webp)

## Warnings

A tile with a warning shows why when you hover over it. If the current type has a warning, it also shows under the tiles. Examples:

- "Needs latitude and longitude columns"
- "Time trends read better as a line than as slices"
- "*n* slices are too many to compare. Use a bar."
- "Rates and averages don't add up to a whole. Use a bar."
- "A line suggests time or order. Categories read better as bars."

## Chart types and what they need

| Type | Needs |
| --- | --- |
| **KPI** | 1 measure |
| **HTML** | text, links and images |
| **Bar** | 1 breakdown + 1 or more measures |
| **Line** | a date (or ordered field) + 1-3 measures |
| **Area** | a date + 1-3 measures |
| **Combo** | a date + 2 or more measures |
| **Pie**, **Donut** | 1 breakdown with up to 8 values + 1 additive measure |
| **Gauge** | 1 measure, best a rate or percentage |
| **Chord** | 2 breakdowns of the same kind (from, to) + 1 measure |
| **Sunburst** | 2-3 nested breakdowns + 1 additive measure |
| **Radar** | 1 breakdown + 3 or more measures |
| **Scatter** | an entity + 2 measures, more than 12 entities |
| **Bubble** | an entity + 3 measures (x, y, size), more than 12 entities |
| **Sankey** | 2 or more breakdowns (source -> target) + 1 measure |
| **Funnel** | ordered stages + 1 measure |
| **Tree** | 2-4 nested breakdowns + 1 measure |
| **Candle** | a date + open, close, low and high values |
| **Graph** | 2 breakdowns that link (from, to) + 1 measure |
| **Treemap** | 1-2 nested breakdowns + 1 positive measure |
| **Boxplot** | 1 breakdown + 1 measure with many rows each |
| **Heatmap** | 2 breakdowns (e.g. weekday x hour) + 1 measure |
| **Point map** | a place (latitude/longitude, or a country, state, province, county or ZIP) + measures |
| **Choropleth** | a country, state, province, US county or ZIP + 1 measure |
| **Path map** | an origin place and a destination place + 1 measure |
| **Seat map** | a fare class (the aircraft is joined for you) + revenue or bookings |
| **Table** | any fields |

For the three map types, see [Add a map](add-a-map.md).

## Related

- [Add and edit widgets](add-and-edit-widgets.md)
- [Add quick calculations, trend lines and forecasts](add-quick-calculations-and-analytics.md)

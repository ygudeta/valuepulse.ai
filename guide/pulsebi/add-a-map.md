---
title: "Add a map"
description: "Show places, regions or routes on a dashboard map and style its markers, colours and basemap."
---

PulseBI has three map types: **Point map** for places, **Choropleth** for shaded regions, and **Path map** for routes from an origin to a destination. All three are drawn on the same map widget with a different layer.

## Before you start

Your dataset needs location fields:

- **Point map**: latitude and longitude columns, or a country, state, province, county or ZIP field.
- **Choropleth**: a country, US state, county (name or FIPS) or ZIP code field.
- **Path map**: an origin place and a destination place, for example origin and destination airport.

## Steps

1. In the dashboard editor, add a widget or select one, and open the **Model** tab. See [Add and edit widgets](add-and-edit-widgets.md).
2. Under **Visualization**, click **Point map**. For **Choropleth** or **Path map**, click **More charts** first.
3. Under **Data**, fill the slots. PulseBI fills them for you when the dataset has matching fields:
   - **Point map**: **Longitude** and **Latitude**, then **Size**: what sets each point's size and colour, for example *Total Passengers*.
   - **Choropleth**: **Region (state or country)**, then **Value**: the number that shades each region.
   - **Path map**: **From** (where each trip starts, for example *Origin Airport*), **To** (where it ends), then **Value**: what the line width and colour show, for example *Revenue*.
4. Click **Apply**.
5. Style the map under **Map style** (see below). Style changes draw at once.
6. Click **Save**, then **Save** in the form.

[//]: # "screenshot: /bi/:id — path map of the busiest routes coloured by average arrival delay"

## Map style options

| Option | Applies to | What it does |
| --- | --- | --- |
| **Shape** | Point map | The marker shape. |
| **Marker size** / **Line width** | Point map / Path map | Make markers or lines bigger or smaller. |
| **Size by** | Point map, Path map | Which measure sets the size, or **Same for all**. |
| **Colour by** | All | Which measure sets the colour, or **Same for all**. |
| **Colours** | All | A colour ramp, or **Custom colour**. |
| **Opacity** | All | How see-through the marks are. |
| **Show names** | All | Label the places. |
| **Region level** | Choropleth | **Auto (from the data)**, **Country**, **States & provinces (world)**, **US state**, **US county** or **US ZIP code (points)**. |
| **Routes shown** | Path map | **10**, **20**, **30**, **50**, **100** or **All**. |
| **Basemap** | All | **Auto (follows theme)**, **Light**, **Normal (grey)**, **Dark**, **Navy**, **Streets**, **Outdoors (terrain)**, **Satellite**, **Ocean** or **None (data only)**. |
| **Washout** | All | Fade the basemap so your data stands out. |
| **Place names and borders** | All | Show or hide labels and borders on the basemap. |
| **Density (heat map)** | Point map | Draw points as a heat map. |

When the colour measure has values on both sides of zero, you also see **Good when** (**Higher** or **Lower**) so the colours read the right way.

## Read a map

- Under the map, a status line counts what it shows, for example "*n* points", "*n* routes" or "*n* regions · click one to drill in".
- Click a region on a choropleth to drill in.

## Related

- [Choose a chart type](choose-a-chart-type.md)
- [Use filters and explore a dashboard](explore-a-dashboard.md)

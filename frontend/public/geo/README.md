Region outlines for choropleth maps. Source: Natural Earth 1:110m (public domain, naturalearthdata.com),
reduced to `code` (ISO 3166-1 alpha-2 for countries, USPS postal code for US states) and `name`, coordinates rounded to 0.01°.

`us-counties.json`: US county outlines (Census cartographic boundaries via plotly/datasets, public domain), `code` = 5-digit FIPS, `name` = "Fulton County, GA".
`us-zip.json`: ZIP code (ZCTA) centroids `{ "30301": [lat, lon] }` from the Census 2020 Gazetteer (public domain); ZIP outlines are too detailed for the browser, so ZIPs are drawn as points.
`provinces.json`: states and provinces of every country (Natural Earth 1:10m admin-1, public domain), simplified to ~0.05° and rounded to 0.01°; `code` = ISO 3166-2 ("CA-ON"), `short` = postal code ("ON"), `name`, `country` = ISO alpha-2.

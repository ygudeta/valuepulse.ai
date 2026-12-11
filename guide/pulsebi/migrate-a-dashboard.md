---
title: "Rebuild a Power BI, Tableau or screenshot dashboard"
description: "Attach a Power BI report, Tableau workbook, screenshot or PDF of a dashboard and let PulseBI rebuild it on your own data."
---

You can move a dashboard from Power BI or Tableau to PulseBI by attaching the file. PulseBI reads its pages, visuals, formulas and filters, rebuilds each visual on your data with the same layout, and reports what it rebuilt and how each field was mapped. It also works from a screenshot or PDF of any dashboard.

## Before you start

- You need a role that can create dashboards.
- Add the data source the dashboard should run on, for example the *Airline 360* data product. PulseBI maps the original fields to this source; it does not connect to Power BI or Tableau.
- Supported files:

  | Source | Files | Notes |
  | --- | --- | --- |
  | Power BI | `.pbix`, `.pbit`, or a zipped PBIP project folder (`.zip`) | Measure formulas (DAX) are compressed inside a `.pbix`, so measures are rebuilt from their names. To carry the DAX over, export a `.pbit` (in Power BI: **File** > **Export** > **Power BI template**). |
  | Tableau | `.twb`, `.twbx` | Worksheets, dashboard layout, calculated fields and filters are read. |
  | Picture | `.png`, `.jpg`, `.jpeg`, `.webp`, `.gif`, or a `.pdf` | Read by AI. Up to 20 MB. |

  Files can be up to 60 MB.

## Steps

1. Click **PulseBI** in the top bar, then **New dashboard**.
2. Under **Data sources**, click **Add source** and pick the data product, table or saved query to build on.
3. In the chat box, click the paperclip and choose the file, or drag the file onto the chat box. A chip shows the file while it is read ("Reading the dashboard…"), then a summary, for example *Tableau · 2 pages · 7 visuals · 3 formulas*.
4. Optional: type instructions, for example *"Rebuild the attached dashboard; use On-Time Rate from the glossary."* If you leave the box empty, PulseBI uses "Rebuild the attached dashboard on this data, page by page."
5. Click **Generate Agentic BI**. If a file is still being read, you see "Still reading the attached dashboard: one moment."
6. Wait for the build. The build trace includes a **Checking the rebuild against your dashboard…** step.
7. Review the migration report in the build trace (see below), then check each page against the original.
8. Click **Save**, fill in the form, and click **Save**.

![Editor chat box with a Tableau workbook attached and its summary chip: 2 pages, 7 visuals, 3 formulas](../images/pulsebi/migrate-a-dashboard-1.webp)

## Read the migration report

The migration step in **How this dashboard was built** shows:

- A summary, for example "7 / 7 visuals rebuilt from *airline-ops.twbx* · 3 formulas translated to SQL".
- One card per original visual, with its title, type and page, and the widget that rebuilds it. A visual that wasn't rebuilt shows **Not rebuilt** and the reason.
- How each original field maps to your data (original field → column). A note appears when the match isn't exact.

![Build trace migration step: 7 / 7 visuals rebuilt from airline-ops.twb, with one card per visual and its field mappings](../images/pulsebi/migrate-a-dashboard-2.webp)

## Tips

- Pages in the original become pages of the new dashboard, and the layout follows the original's positions.
- Chart types are kept where they make sense. Tables and matrices become tables.
- If a slicer's field doesn't exist in your data, that filter is left out. Ask for a replacement in the chat box after the build.
- Attached files are kept for a few hours only, and are not saved with the dashboard. If you see "The attached dashboard file has expired. Attach it again and generate.", attach the file again and click **Generate Agentic BI**.
- To change a rebuilt widget, see [Add and edit widgets](add-and-edit-widgets.md).

## Related

- [Create a dashboard with AI](create-a-dashboard-with-ai.md)
- [Organize pages, filters and click actions](organize-pages-and-filters.md)

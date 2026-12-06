---
title: "Export a dashboard"
description: "Download a dashboard as a PowerPoint deck, a PDF or PNG slides, print it, or save a single widget as an image."
---

You can download a whole dashboard as a slide deck built from its data, in PowerPoint, PDF or PNG format. The deck uses the filters you have on, so you get what you see.

## Before you start

You need permission to view the dashboard.

## Download the dashboard

1. Open the dashboard and set the filters you want. See [Use filters and explore a dashboard](explore-a-dashboard.md).
2. Click **⋯** in the header and choose one of:
   - **Download PowerPoint**: a `.pptx` file with native, editable charts and text.
   - **Download PDF**: a `.pdf` file with the same slides.
   - **Download slides as images (PNG)**: one `.png` file per slide, in a `.zip` file when there is more than one slide.
3. The header shows "Reading the latest numbers…", then "Making the file…". When the file is ready, it downloads and you see "Downloaded: *n* slides".

![Dashboard ⋯ menu with Download PowerPoint, Download PDF and Download slides as images (PNG)](../images/pulsebi/export-a-dashboard-1.webp)

## What's in the deck

The deck is built from the dashboard's queries at the moment you download it, not from a screenshot. It contains:

- A cover and a summary slide with findings and cautions, including the filters you had on (for example "Region = West").
- Each page's KPI tiles.
- One slide per chart, titled with its finding, with a "Based on" line that names the data.
- Tables and the definitions of the metrics used.

In PowerPoint, the charts are native charts, so you can use **Edit data** on them. The file name is the dashboard's name.

The deck uses the same slide format as WorkIQ decks. See [WorkIQ](../workiq/index.md).

## Print the dashboard

Click **⋯** › **Print** to print the page on screen, or save it as a PDF from your browser's print dialog.

## Download or print one widget

Hover over the widget's **⋯** menu and choose **Image** to download it as a picture, or **Print** to print it.

## Send exports on a schedule

To email the deck automatically, set up a subscription and choose **PDF (every chart, as in the export)** or **PowerPoint (editable charts)**. See [Subscribe people to a dashboard by email](subscribe-to-a-dashboard.md).

## Related

- [Subscribe people to a dashboard by email](subscribe-to-a-dashboard.md)
- [Use filters and explore a dashboard](explore-a-dashboard.md)

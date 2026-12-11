---
title: "See a file's details, sources and storage location"
description: "Open the details panel to see who has access, which data a file was built from, its storage path, and its lineage."
---

The details panel shows facts about a file: who can open it, which data products and tables it was built from, its size and version, and (for owners) exactly where it is stored in the cloud.

## Before you start

- Anyone who can open a file can see its details.
- Only the file's owners see the **Storage** section.

## Open the details panel

1. In **WorkIQ**, select a file in the list.
2. Select the **Details** button (the info icon at the top right of the file list), or right-click the file and select **File information › Details**.

The panel stays open as you select other files. Select one file to see its details; with nothing selected it shows the current folder.

![Details panel with Who has access, Built from, Details and Storage](../images/workiq/view-file-details-and-lineage-1.webp)

## What the panel shows

| Section | What it tells you |
| --- | --- |
| **Who has access** | Avatars of people with access, and a globe if a public link is on. **Manage access** opens the share dialog. |
| **Built from** | Data products and tables the file was made from, and how: **research** (PulseIQ research), **dataset** (loaded into a sheet) or **written** (written by PulseIQ from the data). Tables show their warehouse and full name, for example `catalog.schema.table`. Select one to open it. |
| **Details** | **Type**, **Size**, **Location** (folder path), **Owner**, **Date modified**, **Created** and **Version**. |
| **Storage** | Where the current version is stored: the cloud (Amazon S3, Azure Data Lake Storage, Google Cloud Storage, or the valuepulse server), the connection name and the full path, such as `s3://…`, `abfss://…` or `gs://…`. |

## Copy the storage path

1. In **Storage**, select **Copy path**. The message **Path copied** confirms it.
2. For Amazon S3 and Google Cloud Storage, select **Open in console** to open the object in the cloud provider's console (you need your own access to that account).

If your company stores files on the server and copies them to the cloud on a schedule, a second block, **Cloud copy**, shows the copy's path. See [Choose where WorkIQ files are stored](choose-where-files-are-stored.md).

## Open the lineage

1. Right-click the file and select **Lineage**.
2. If the file was built from one data product, its lineage graph opens. If it was built from several, pick one in **Trace lineage from**.

If nothing is recorded yet, WorkIQ says: "No data products are recorded for this yet: lineage appears when content is built from a product, asset or table."

From the other direction, a data product or table's lineage shows **Built on this**: the documents, wiki pages and dashboards made from it that you can open.

## Related

- [Ask PulseIQ while you edit a file](ask-pulseiq-in-a-file.md)
- [Load data into a spreadsheet](load-data-into-a-sheet.md)
- [Data products](../data-products/index.md)

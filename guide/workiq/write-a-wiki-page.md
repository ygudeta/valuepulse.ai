---
title: "Write a wiki page"
description: "Create a wiki page from a template, edit it, set its type and summary, link data, and organize pages in the tree."
---

Wiki pages are rich-text pages in a space. Each page has a type, an owner, a version history, and links to the data it describes.

## Before you start

- You need **Editor** or **Owner** access to the space.

## Create a page

1. Select **WorkIQ › Wiki** and open a space.
2. Select **New page** under the page tree. To add a page under another page, hover it in the tree and select its **+**, or use **New page** in the page's ⋯ menu.
3. In **Start from**, pick a template:

| Template | Page type |
| --- | --- |
| **Blank** | Guide |
| **Overview** | Overview |
| **How-to guide** | Guide |
| **Reference** | Reference |
| **Troubleshooting** | Troubleshooting |
| **Runbook** | Guide |
| **Meeting notes** | Reference |
| **Decision record** | Reference |

4. The page opens in edit mode with the template's headings.

![Wiki page in edit mode with the Page settings side panel](../images/workiq/write-a-wiki-page-1.webp)

## Edit a page

1. Open the page and select **Edit**.
2. Change the title at the top and the content in the editor.
3. In **Page settings**, set:
   - **Type**: **Overview**, **Guide**, **Reference** or **Troubleshooting**.
   - **Category**: a free-text label.
   - **Summary (shown under the title)**.
   - **Review by**: the date the page should be checked again.
4. To link data, type in **Link data** (**Search data products and tables**) and pick a result. The page then shows up in that data's lineage.
5. Select **Save**, or **Cancel** to discard your changes.

There is no live co-editing, edit lock or conflict warning: if two people edit the same page, the last **Save** wins. The earlier save is still in **Version history**, so you can restore it.

## Organize pages

- Drag a page in the tree to move it under another page or change its order.
- Use **Filter pages** above the tree to find a page by title.
- Each page shows **On this page** (its headings), **In this section** (its child pages), **Previous** and **Next**, and **Linked from** (pages that link to it).

## Other page actions

- **Version history** (history icon): see earlier versions and **Restore** one.
- **Copy link** (link icon).
- ⋯ menu: **Lineage** (the data products the page is built on) and **Delete forever**, which also deletes the pages under it.

## Related

- [Co-author a wiki page with PulseIQ](co-author-a-wiki-page.md)
- [Verify a wiki page](verify-a-wiki-page.md)
- [Create a wiki space](create-a-wiki-space.md)

---
title: "Manage domains"
description: "Add, rename or delete business domains and choose which roles and teams find or read their data products."
---

Domains are your business areas, such as *Finance* or *Flight Operations*. Data products and people belong to a domain. By tagging a role or team to a domain, you decide who finds that domain's data products and who can also read their data.

## Before you start

- To add, rename or delete domains you need permission to update company settings.
- To change which groups have access to a domain you need permission to manage access on data products.
- Picking an industry on the **Company** page can add a ready-made set of domains. See [Update company settings](company-settings.md).

## How sensitivity and domains work together

The **Domains** page explains the three sensitivity levels a data product can have:

| Sensitivity | Who finds it | Who reads its data |
|---|---|---|
| **Internal** | Everyone | Data roles and groups tagged **Can read data** |
| **Confidential** | Everyone | Only by request (30 days) |
| **Restricted** | Only the domain's groups | Only by request (14 days) |

A group tagged **Can find** finds the domain's data products and reads their documentation. A group tagged **Can read data** also reads the data of the domain's **Internal** products. Confidential data and Restricted products always need an [access request](handle-access-requests.md).

## Add a domain

1. Open the gear icon, choose **Access Management**, then **Domains**.
2. Select **Add domain**.
3. Pick a **Symbol**, enter a **Name** (for example *Crew Management*) and an optional **Acronym** (up to 8 characters).
4. Select **Save**.

[//]: # "screenshot: /access/domains — Domains table with Data products, People and Groups with access columns"

## Choose who finds or reads a domain's products

1. On the **Domains** page, select **Edit** on the domain's row. The **Edit** dialog opens with **Details** and **Groups with access**.
2. Under **Add a role or team**, open **Choose…** and pick a role or team. It is added as **Can find**.
3. Change the level to **Can read data** where the group should also read the data of Internal products.
4. To take a group off, use the remove button in its row.
5. Select **Save**.

Example: Maya Chen tags the team *Operations analysts* to *Network & Scheduling* as **Can read data**. Its members can now query Internal network products, still find the Confidential ones, and ask for access to their data.

## Rename or delete a domain

- To rename, select **Edit**, change **Name**, **Acronym** or the symbol, and select **Save**.
- To delete, select **Edit**, then **Delete**, and confirm. Its group tags are removed too.

> **Note:** A domain that still has data products or people can't be deleted. Move them to another domain first.

## Related

- [Grant data access to a product](grant-data-access.md)
- [Handle access requests](handle-access-requests.md)
- [Data products](../data-products/index.md)

---
title: "Grant access to a data product"
description: "Give people or roles time-bound access to a data product, using an access level or custom permissions."
---

As a product steward you decide who can see, query, edit or govern a product. Every grant names who gets access, what they can do and for how long. Access ends on its own; nothing needs cleaning up later.

## Before you start

- You need the **Grant access** permission on the product (part of the **Steward** access level).
- Grants go to people or to roles. To give a whole team access, grant it to their role. See [Admin overview](../admin/index.md).

## Steps

1. Click **Products** in the top bar.
2. Hover the product's **⋯** menu and choose **Permissions**. The tab lists the "Grants given for this entity" with their **Principals**, **Accesses**, **Expiration** and when each was **Last used**.
3. Click **Add**. The **Grant access** dialog opens.
4. Under **Who**, type in **Search people or roles** and pick one or more people or roles, for example Daniel Okafor and the **Network Planning** role. Click **Add more…** to add others.
5. Under **What they can do**, choose an access level:

   | Level | What it gives |
   | --- | --- |
   | **Viewer** | Browse details, insights, semantics, lineage, ontology and glossary. |
   | **Analyst** | Everything a viewer can, plus ask AI and query the data. |
   | **Editor** | Analyst, plus edit the product and curate its glossary. |
   | **Steward** | Editor, plus certify, archive and manage who has access. |
   | **Custom** | Pick individual permissions, grouped as **Discover**, **Use the data**, **Curate**, **Govern** and **Manage access**. |

   Levels your company saved also appear here, marked **Your company**. Levels that can change things are marked **Elevated**.
6. Under **For how long**, pick a duration or a date. Read-only access can last up to 90 days (30 by default). Elevated access (edit, certify, share) can last up to 14 days (7 by default).
7. Optional: under **Why**, say what the access is for, for example "Q4 disruption analysis for the ops review". It is kept for audit.
8. Check **What will happen**. It lists, in plain words, what the people will and won't be able to do, and the date access ends automatically.
9. Click **Grant access**.

[//]: # "screenshot: /products — Grant access dialog with a person picked, Analyst selected and the What will happen preview"

> **Note:** **Delete product** is never part of a level. You must pick it under **Custom** on purpose.

## Save a custom set as a level

If you often grant the same custom permissions, choose **Custom**, tick the permissions, then click **Save as access level**. Enter a **Name** (for example "Finance Auditor") and what it's for, then click **Save level**. It shows up next to **Viewer**, **Analyst**, **Editor** and **Steward** for everyone in your company.

## Change or remove a grant

- To change a grant, open its options on the **Permissions** tab and choose **Edit**, then **Save changes**.
- To pause a grant without deleting it, turn its status off in **Edit**. The grant then shows "Paused: this grant gives no access".
- To remove it, choose **Delete**.

## Related

- [Request access to a data product](request-access-to-a-data-product.md)
- [Publish a data product](publish-a-data-product.md): sensitivity decides who finds the product and whether its data needs a request.
- [Admin overview](../admin/index.md)

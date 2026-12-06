---
title: "Grant access to a data product"
description: "Choose who can open a data product, then give people or roles time-bound access with an access level or custom permissions."
---

As a product steward you decide who can see, query, edit or govern a product. Two things decide it:

- **General access**: whether everyone in the company can open the product, or only the people you list.
- **Grants**: extra access for specific people or roles. Every grant names who gets access, what they can do and for how long. Access ends on its own; nothing needs cleaning up later.

Grants only add access. Adding or removing a grant never changes General access.

## Before you start

- You need the **Grant access** permission on the product (part of the **Steward** access level).
- Grants go to people or to roles. To give a whole team access, grant it to their role. See [Admin overview](../admin/index.md).

## Choose who can open the product

1. Click **Products** in the top bar.
2. Hover the product's **⋯** menu and choose **Permissions**.
3. At the top, in the **General access** card, use **Who can open it**:

   | Setting | Who can open it |
   | --- | --- |
   | **Company** | Everyone whose role allows reading data products. |
   | **Restricted** | Only the owner and the people, teams and roles listed in the grants below. |

4. If you pick **Restricted**, a box asks you to confirm. Click **Restrict**. People who only got in through their role lose access right away.

**Company** isn't available for **Confidential** and **Restricted** products: their data always needs a grant or an approved request.

When a product is **Restricted**, people can still find it: its name, description, owner and sensitivity show on the **Products** page and in search, and they can request access. Its documentation, semantics, preview and data stay closed to them. People who manage access to products can read its documentation and semantics, but not its data, unless they are granted.

Each change is recorded in the audit log with who made it and the old and new setting.

> **Note:** A new product starts as **Company** if it is **Internal**, and as **Restricted** if it is **Confidential** or **Restricted** or one of its tables has columns classified as PII. If your company keeps new data products closed by default, every new product starts as **Restricted**. Admins set this under **Access Management** › **Data access** › **Default access for new data products**.

![Permissions tab with the General access card and the Who can open it selector](../images/data-products/grant-access-to-a-data-product-1.webp)

## Give access to people or roles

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

![Grant access dialog with a person picked, Analyst selected and the What will happen preview](../images/data-products/grant-access-to-a-data-product-2.webp)

> **Note:** **Delete product** is never part of a level. You must pick it under **Custom** on purpose.

## Save a custom set as a level

If you often grant the same custom permissions, choose **Custom**, tick the permissions, then click **Save as access level**. Enter a **Name** (for example "Finance Auditor") and what it's for, then click **Save level**. It shows up next to **Viewer**, **Analyst**, **Editor** and **Steward** for everyone in your company.

## Change or remove a grant

- To change a grant, open its options on the **Permissions** tab and choose **Edit**, then **Save changes**.
- To pause a grant without deleting it, turn its status off in **Edit**. The grant then shows "Paused: this grant gives no access".
- To remove it, choose **Delete**.

Removing a grant takes away only what that grant gave. If the product is **Company**, the people keep what their role allows.

## Related

- [Request access to a data product](request-access-to-a-data-product.md)
- [Publish a data product](publish-a-data-product.md): sensitivity decides who finds the product and whether its data needs a request.
- [Admin overview](../admin/index.md)

---
title: "Review access risk"
description: "Find access to data products and connections that is permanent, unused, elevated or about to expire, and clean it up."
---

**Access risk** shows who holds access to data products and connections, for how long, and whether they use it. It suggests clean-ups and lets you expire or revoke grants in bulk.

## Before you start

- **Access risk** shows in the Access Management navigation only if you can open governance pages.
- To see the grants, you also need permission to list access on data products. Otherwise the section shows a short description only.

## Steps

1. Open the gear icon, choose **Access Management**, then **Access risk**.
2. At the top, check the policy for **Data products** and **Connections**: how many days read-only and elevated access can last.
3. Read the risk cards. Each shows a number of **grants**, the change **vs 30 days ago** and a small trend line. Select a card to filter the table by it. The filters are:

   | Filter | Meaning |
   |---|---|
   | **Permanent** | Grants with no end date |
   | **Unused** | Grants nobody has used recently |
   | **Elevated** | Grants that allow editing, certifying or sharing |
   | **Expiring soon** | Grants that end soon |
   | **Expired** | Grants that have ended |

4. Under **Suggestions**, act on what valuepulse proposes: **Expire in N days** sets an end date on the listed grants, **Revoke** removes them (select **Click again to revoke** to confirm), and **Review** filters the table to expiring grants.
5. In the grants table, filter by **Resource** (**All resources**, **Data products**, **Connections**) or search with **Search people or products**. Columns: **Identity**, **Resource**, **Access**, **Expiration**, **First granted**, **Last used** and **Risks**.
6. Tick rows and use **Expire in N days** or **Revoke** to change them together. Each row also has its own buttons.

![Access risk cards, Suggestions and grants table](../images/admin/review-access-risk-1.webp)

## What happens next

A message confirms how many grants were updated. If some couldn't be changed (for example an owner's access), the message says how many and why. Owners and custodians are labelled **Owner or custodian**.

## Related

- [Grant data access to a product](grant-data-access.md)
- [Read the audit log](read-the-audit-log.md)

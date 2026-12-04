---
title: "Grant data access to a product"
description: "Set who can find a data product, give people or roles access directly, and extend or remove existing access."
---

Most data access comes from approved [access requests](handle-access-requests.md). You can also give access directly on a data product, set how sensitive it is, and review every grant in one place on the **Data access** page.

## Before you start

- You need permission to manage access on the product (or be its owner) to change its general access or add grants.
- Access you give is time-bound: read-only access and elevated access (edit, certify, share) each have a maximum number of days, shown on the product's **Permissions** tab. Owners and custodians can keep standing access.

## Set general access on a product

1. Open the data product, open its menu and choose **Permissions**.
2. At the top, the **General access** card says who can find the product and how its data is given.
3. In the first selector (sensitivity), pick **Internal**, **Confidential** or **Restricted**.
4. In the second selector (who can find it), pick **Organization** (everyone can find it and read its documentation) or **Restricted** (only its owner, access managers and the people, roles and domain groups listed can find it).

If the product has a domain, the card also lists the domain's groups and whether they **Can find** or **Can read data**. To change those, see [Manage domains](manage-domains.md).

[//]: # "screenshot: product Permissions tab — General access card with Sensitivity and Who can find it selectors"

## Give access to people or roles

1. On the product's **Permissions** tab, select **Grant access**. The **Grant access** dialog has four steps.
2. **Who**: search with **Search people or roles** and pick one or more, for example Sofia Rossi or the *Finance analyst* role. Select **Add more…** to add others.
3. **What they can do**: pick an access level:

   | Level | What it allows |
   |---|---|
   | **Viewer** | Browse details, insights, semantics, lineage, ontology and glossary. |
   | **Analyst** | Everything a viewer can, plus ask AI and query the data. |
   | **Editor** | Analyst, plus edit the product and curate its glossary. |
   | **Steward** | Editor, plus certify, archive and manage who has access. |
   | **Custom** | Pick individual permissions. You can **Save as access level** to reuse the set later. |

4. **For how long**: pick how long the access lasts. It ends on its own; nothing to clean up later.
5. **Why**: optionally add a reason, kept for audit, for example *Q4 disruption analysis for the ops review*. You can also change the grant's **Name**.
6. Check **What will happen**, which lists what the people will and won't be able to do and when access ends.
7. Select **Grant access**.

> **Note:** While nothing is granted on a product, anyone whose role allows it can open it. The **Applied policy** card shows **Open to roles** in that case. The product owner can select **Restrict to specific people** (select it again to confirm) so only the owner, custodians and people you grant can open it.

[//]: # "screenshot: product Permissions tab — Grant access dialog on the What they can do step"

## See and change existing access

The product's **Permissions** tab lists everyone with access, with **Access**, **Source**, **Expiration** and **Last used**. Filter by access type, by **Direct grant** or **Inherited**, or with **Filter by person or role**. Tick direct grants and select **Revoke** to remove them.

For all products at once, open **Access Management › Data access**:

1. The page lists who can read the data of each 360 product and asset, how they got it and when it ends. Counts at the top show **active**, **ending within 7 days**, **expired** and **from requests**.
2. Filter by status (**All**, **Active**, **Ending soon**, **Expired**), by how it was given (**Any way**, **By request**, **Given directly**, **By domain**), or by kind (**All data**, **360 products**, **Assets**). Search with **Search products, assets, people and roles**.
3. On a row, select **Extend** (or **Renew** for expired access) and pick a new **Access ends on** date, then **Save**.
4. To take access away, select **Remove** and confirm. They lose access to its data right away and can ask again with a new request.

> **Note:** Products and assets that have no access listed on **Data access** are open to everyone whose role has their data permissions.

## Related

- [Handle access requests](handle-access-requests.md)
- [Review access risk](review-access-risk.md)
- [Data products](../data-products/index.md)

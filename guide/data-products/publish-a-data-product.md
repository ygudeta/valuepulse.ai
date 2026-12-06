---
title: "Publish a data product"
description: "Publish one or more tables as asset products, or combine assets into a 360 product, with a domain, sensitivity, approvers and owners."
---

Publishing turns a table into a data product that people can find, ask about and request. An **Asset** product is a curated table. A **360** product combines several assets into one complete view and gets an [ontology](../ontology/index.md).

## Before you start

- You need permission to create products. If the **Add** button is missing on the **Products** page, ask an admin.
- For an **Asset** product, the table must be in a [connection](connect-a-data-source.md) you can see.
- For a **360** product, the assets it combines must already be published.
- Decide who approves access requests (approvers) and who owns the product (owners).

## Steps

1. Click **Products** in the top bar, then **Add**. The **Publish product** form opens.
2. Choose the type:
   - **Asset** ("Curated data resource") to publish one or more tables.
   - **360** ("Complete unified view") to combine published assets.
3. Leave **Enabled** on. If you turn it off, the product stays private to its owner.
4. **Name**:
   - For a **360** product, enter a name, for example `US Airline Operations 360`.
   - For an **Asset** product, the name is optional: each table is published under its own name.
5. Pick the **Domain**, for example **Network & Scheduling**. valuepulse suggests one from the data you pick.
6. Choose the **Sensitivity**. valuepulse suggests the strictest level of the data you picked.

   | Level | Who finds it | How its data is given |
   | --- | --- | --- |
   | **Internal** | Everyone | Data for data roles and "Can read data" groups. |
   | **Confidential** | Everyone | Data only by request (30 days). |
   | **Restricted** | Only its domain's groups | Data by request (14 days). |

   Under the levels, the form shows **Who can open it**: **Company** (everyone whose role allows reading data products) or **Restricted** (only the people you share it with). **Confidential**, **Restricted** and tables with PII columns start as **Restricted**. You can change it later on the product's **Permissions** tab. See [Grant access to a data product](grant-access-to-a-data-product.md).

7. Optional: enter a **Description**.
8. Add the data:
   - For an **Asset** product, under **Repository** click **Add table**. Pick a connection, then click each table you want in the tree, and click **Done**. If you pick several tables, each one becomes its own uncertified product.
   - For a **360** product, under **Assets** click **Add asset**. Search with "Search assets by name or description…", click each asset, and click **Done**.
9. Under **Approval tiers**, click **Add approver** and pick a **Signatory** for each tier. Set the **SLA contract hours** for each tier: how long the approver has to decide on a request.
10. Under **Product owners**, you are added as owner. Click **Add owner** to add a **Custodian**.
11. Optional: click **Auto** to let the AI draft the name and description from the data.
12. Click **Save**. If something is missing, the form tells you next to **Save**, for example "Add a domain and an approver to publish".

![Publish product form with 360 selected, name, domain, sensitivity, description and assets](../images/data-products/publish-a-data-product-1.webp)

## What happens next

- The product appears on the **Products** page with the status **Draft**.
- valuepulse drafts the glossary with AI in the background, so you don't need to start it. For a 360 product with two or more assets, it also drafts the ontology the same way: it first finds the relationships between the tables, then builds the ontology. You can follow these runs on the **Jobs** page. A 360 product with a single asset gets neither draft.
- Next steps: [add glossary terms and KPIs](add-glossary-terms-and-kpis.md), [grant access](grant-access-to-a-data-product.md), and [certify the product](certify-a-data-product.md).

> **Note:** To change a published product later, open its **⋯** menu and choose **Edit**. On an existing product you can replace its table with **Select**, but you can't change its type.

## Related

- [Certify a data product](certify-a-data-product.md)
- [Ontology overview](../ontology/index.md)
- [Admin overview](../admin/index.md): domains and roles.

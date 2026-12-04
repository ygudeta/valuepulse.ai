---
title: "Certify a data product"
description: "Mark a data product as trusted, have its glossary certified by a reviewer, and archive or return it to draft."
---

Certification tells everyone that a product, or its business definitions, has been checked and can be trusted. There are two separate certifications:

- **The product** (its status: **Draft**, **Certified** or **Archived**), set by a steward.
- **The glossary** (its business definitions), certified by a named reviewer. Dashboards built on the product show "Business definitions are certified" only while that glossary version is certified.

A 360 product's ontology has its own certification. See [Certify the ontology](../ontology/certify-the-ontology.md).

## Before you start

- To certify, archive or return a product to draft you need the **Certify** permission on it (part of the **Steward** access level).
- Check the product first: its description, owners, approvers, glossary and data quality. See [Set up a table quality report](set-up-a-quality-report.md).

## Certify the product

1. Click **Products** in the top bar.
2. Hover the product's **⋯** menu and choose **Certify**. This option only shows while the product is a **Draft**.
3. In the **Certify** dialog, enter a **Description** of what you checked, for example "Checked row counts and delay columns against the BTS on-time report for October 2026."
4. Click **Certify**.

[//]: # "screenshot: /products — Certify dialog with the product profile and the Description field"

The product card now shows **Certified**. You can filter the **Products** page by **Status** › **Certified**. Certifying the product doesn't require its glossary or ontology to be certified first.

> **Note:** In the current release the server doesn't accept the change sent by the **Certify**, **Archive** and **Draft** dialogs, so selecting the button shows an error and the status stays the same. Ask your valuepulse contact if you need a product's status changed.

### Archive or return to draft

- To retire a certified product, choose **Archive** in its **⋯** menu, enter a **Description** and click **Archive**.
- To take a certified or archived product back to draft, choose **Draft** in its **⋯** menu and click **Draft**.

## Certify the glossary

### Ask for certification

1. Open the product's **⋯** menu and choose **Glossary**.
2. In the bar above the glossary (it shows **Not certified** or **Changed since certified**), click **Request certification**.
3. In the **Glossary certification** dialog, under **Ask for certification**:
   - Pick the **Reviewer** ("Choose who should certify it…").
   - Choose the **Review type**:
     - **Business**: are these the terms, definitions and rules the business uses?
     - **Technical**: do the definitions match the tables, columns and calculations behind them?
   - Optionally explain **Why should this be certified?**
4. Click **Request certification**.

The bar now shows **Review requested** and "Waiting for … to certify it." To cancel, open the dialog and click **Withdraw my request**.

> **Note:** If nobody else is in your company yet, the dialog says so. Use **Invite in Users** to invite a colleague first.

### Review as the reviewer

1. Open the product's glossary. The bar shows **Waiting for your review**. Click **You confirm**.
2. Read the request and the glossary. Optionally note **What did you check?** (kept in the history).
3. Click **Certify v1** (the version number) or **Reject request**.

### Withdraw a certification

The product's owner, or the person who certified it, can click **Withdraw certification** in the **Glossary certification** dialog. The **History** section lists every request, certification, rejection and withdrawal.

## Related

- [Add glossary terms and KPIs](add-glossary-terms-and-kpis.md)
- [Grant access to a data product](grant-access-to-a-data-product.md)
- [Certify the ontology](../ontology/certify-the-ontology.md)

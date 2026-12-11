---
title: "Certify the ontology"
description: "Review each AI-drafted entity, fix attributes with no data, and certify the ontology so it can be trusted."
---

An ontology starts as an **AI draft**. Before it can be certified, a person must review every entity and every attribute must map to a real column. A certified ontology tells PulseIQ, PulseBI and DecisionIQ users that its entities and links were checked.

## Before you start

- To mark entities as reviewed you need the **Edit product** permission. To certify you need the **Certify** permission (part of the **Steward** access level).
- Open the ontology: **Products** › the 360 product's **⋯** menu › **Ontology**.

## Steps

1. Check the status in the header: **AI draft** and "%done% of %total% entities reviewed", with a progress bar.
2. If you see "%count% attribute(s) match no source column", fix those first. Hover the warning for details, then edit each flagged entity and pick a column or remove the attribute. See [Edit entities and relationships](edit-entities-and-relationships.md).
3. For each entity, click it in the graph and read its **Entity** tab: the source table, the attributes and their columns, and the relationships.
4. If it is right, click **Mark reviewed**. If not, click **Edit**, fix it and **Save changes**; an edited entity counts as reviewed ("Edited by …").
5. When every entity is reviewed and no attribute is missing a column, click **Certify ontology** in the header.

![Ontology header showing AI draft, 4 of 4 entities reviewed, and the Certify ontology button](../images/ontology/certify-the-ontology-1.webp)

If **Certify ontology** is greyed out, hover it to see why: "Review every entity before certifying" or "Fix the attributes that match no source column first."

## What happens next

- The header shows "Certified by … on …".
- Any later saved change returns the ontology to draft. Certify it again after review.
- To make changes on purpose, click **Return to draft**.
- The clock icon opens the **Change history**: who edited, reviewed or certified, and when.

> **Note:** Saving decision rules with **Save & certify** in the rules panel also certifies the ontology. See the [DecisionIQ overview](../decisioniq/index.md).

## Related

- [Edit entities and relationships](edit-entities-and-relationships.md)
- [Certify a data product](../data-products/certify-a-data-product.md)
- [Ontology overview](index.md)

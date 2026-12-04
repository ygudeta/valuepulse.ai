---
title: "Explore the ontology graph"
description: "Open a 360 product's ontology, find an entity, read its attributes and browse its rows and related records."
---

The ontology graph shows a 360 product's entities and how they relate. From any entity you can read where its data comes from, browse its rows, and follow relationships from one record to the related ones, for example from a flight to its aircraft and its departure airport.

## Before you start

- You need the **View ontology** permission on the product (part of every access level). To see rows on the **Data** tab you also need **Query data**. [//]: # "verify: which permission the ontology Data tab (GET /products/{id}/ontology/data) requires"
- The product must be a **360** product.

## Open the graph

1. Click **Products** in the top bar.
2. Hover the 360 product's **⋯** menu and choose **Ontology**.

Each circle is an entity; each line is a relationship. Colors group entities by type.

[//]: # "screenshot: /products — Ontology graph with the Flight entity selected and its preview panel on the Entity tab"

## Find your way around

- **Search**: type an entity name in the header search box to highlight it. Click the × to clear.
- **Filter**: open the filter button to show or hide entity **Types** and relationship **Edges**. Each shows how many there are.
- **View mode**: switch between **Simple** (circles) and **Details** (cards with attributes).
- **Choose product**: jump to another 360 product's ontology.
- **Options**: change the orientation, gaps and curvature, or **Export to image**.
- Drag to move, and scroll to zoom.

## Read an entity

Click an entity. A panel opens with three tabs: **Entity**, **Data** and **Graph**.

The **Entity** tab shows:

- The source table this entity reads, and the column behind each attribute.
- A warning on any attribute that matches no column: "Not in the source table: this attribute matches no column, so it has no data." See [Edit entities and relationships](edit-entities-and-relationships.md) to fix it.
- Its review status (**AI suggested**, **Reviewed by …** or **Edited by …**) and, if you may edit, **Mark reviewed** and **Edit**.

Click the eye icon (**Hide**) to close the panel.

## Browse rows and related records

1. Open the **Data** tab. It lists the entity's rows from the source, for example the flights of the US Airline Operations 360 product.
2. Use the search box above the table to filter the loaded rows.
3. To follow a relationship, hover the arrow at the start of a row. Under **Explore related**, pick a related entity, for example **Aircraft**. The tab now lists the rows linked to that record.
4. The breadcrumb at the top shows the path you followed. Click a step to go back.

If a row has no linked records, you see **Nothing linked**.

> **Note:** If the product has actions on this entity, a ⚡ button appears on each row. See [Define and run actions](define-and-run-actions.md).

## Explore as a graph

Open the **Graph** tab to see the entity's records and their related records as a network. You can also ask a question there. See [Ask questions on the Graph tab](ask-questions-on-the-graph.md).

## Related

- [Edit entities and relationships](edit-entities-and-relationships.md)
- [Ask questions on the Graph tab](ask-questions-on-the-graph.md)
- [Ontology overview](index.md)

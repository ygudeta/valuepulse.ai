---
title: "Ontology overview"
description: "What a 360 product's ontology is, where to open it, and which task page to read for exploring, editing, certifying, acting and asking."
---

The ontology describes a 360 product in business terms: the things it is about (entities such as **Flight**, **Aircraft** or **Airport**), their attributes, and how they relate (an aircraft *operates* flights, a flight *departs from* an airport). It sits on top of your warehouse tables. The data stays where it is; the ontology tells ValuePulse how to read and link it.

## Where to find it

1. Click **Products** in the top bar.
2. Hover a **360** product's **⋯** menu and choose **Ontology**.

The ontology opens as a full graph. Only 360 products have an ontology. A small preview also appears on the product's **Details** tab.

[//]: # "screenshot: /products — Ontology dialog for 'US Airline Operations 360' with the entity graph and the header buttons"

The header shows:

- The counts of **Entities**, **Relationships** and **Attributes**.
- The review status: **AI draft** with how many entities are reviewed, or "Certified by … on …".
- **Add entity**, **Certify ontology**, and the change history (clock icon), if you may edit or certify.
- **Actions**: governed changes to the data.
- **Automations**: monitors that alert people or propose actions.
- **Where this ontology's data is read**: **Compute pushdown** (the source's own compute, the default) or a composable engine.
- **Import** (build from a file) and export.
- View mode, product picker, filter, **Search** and graph **Options**.

> **Note:** **Decision rules** (the rules button in the header) feed DecisionIQ scenarios. See the [DecisionIQ overview](../decisioniq/index.md).

## Key ideas

| Term | Meaning |
| --- | --- |
| Entity | A business object, backed by one source table. Each row of the table is one instance, for example one flight. |
| Attribute | A property of an entity, mapped to a column of its table. |
| Relationship | A named link between two entities, for example `OPERATES`, joined on a pair of columns. |
| AI draft | The ontology as the AI generated it. Each entity must be reviewed by a person before the ontology can be certified. |
| Certified | Every entity has been reviewed and the ontology is marked as trusted. Editing it returns it to draft. |
| Action | A governed change to a row (for example, mark an aircraft as grounded), requested on a row and approved by the product's owners. |
| Automation | A check that runs on a schedule, emails people and can propose an action when a condition is met. |
| Answer graph | The rows a question's answer counted, drawn as a graph, with links that are real joins in the data. |

## Tasks

1. [Explore the ontology graph](explore-the-ontology-graph.md)
2. [Edit entities and relationships](edit-entities-and-relationships.md)
3. [Certify the ontology](certify-the-ontology.md)
4. [Define and run actions](define-and-run-actions.md)
5. [Set up automations](set-up-automations.md)
6. [Ask questions on the Graph tab](ask-questions-on-the-graph.md)

## Related

- [Data products and Explorer overview](../data-products/index.md)
- [Publish a data product](../data-products/publish-a-data-product.md): create a 360 product.
- [PulseIQ overview](../pulseiq/index.md)
- [DecisionIQ overview](../decisioniq/index.md)

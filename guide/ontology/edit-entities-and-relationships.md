---
title: "Edit entities and relationships"
description: "Add or change an ontology's entities, attributes and relationships, and set the columns each relationship joins on."
---

The AI drafts the ontology from the product's tables, but you know the business. Edit it so each entity maps to the right table, each attribute to the right column, and each relationship joins on the right columns. Good joins matter most: they decide which records the Data tab, the Graph tab and PulseIQ link together.

## Before you start

- You need the **Edit product** permission on the 360 product (part of the **Editor** and **Steward** access levels).
- Open the ontology: **Products** › the product's **⋯** menu › **Ontology**.

> **Note:** Saving a change to a certified ontology removes its certification ("Saved. Certification was removed because the ontology changed."). Someone with **Certify** permission must certify it again.

## Edit an entity

1. Click the entity in the graph, then click **Edit** on its **Entity** tab.
2. Change the **Entity name**, **Type** or **Description** if needed.
3. Under **Attributes**, for each attribute:
   - Check the **Attribute name** and its type.
   - Pick the **Column** it reads. An attribute marked "No matching column — choose one" has no data until you pick one.
   - Click the lock button to make the attribute **Owners only: others see •••**. Click again to make it visible to everyone who can read the product.
   - Click **Delete** to remove it.
4. Click **Add attribute** to add one, or **Add remaining columns** to add every column of the source table that isn't an attribute yet (technical load columns are skipped).
5. To hide all rows of this entity from everyone except the product's owners, tick **Only the product's owners see its rows**.
6. Click **Save changes**.

![Entity editor for Flight with attributes, their columns and a relationship joined on tail_number](../images/ontology/edit-entities-and-relationships-1.webp)

## Add a relationship and its join columns

1. In the entity editor, under **Relationships**, click **Add relationship**.
2. Click the arrow to set the direction: **This links to** (outgoing) or **Linked from** (incoming).
3. Type the relationship name, for example `OPERATED_BY` (the box shows "Relationship (e.g. HAS_ASSIGNMENT)").
4. Pick the **Related entity**, for example **Aircraft**.
5. Under **Joined on**, set the columns that link the two tables:
   - Click **Suggest from data**. valuepulse checks which columns share values in the data ("Checking which columns match in the data…") and fills in the strongest pair, for example `tail_number = tail_number`, with how many sampled values match ("%m% of %n% values match").
   - Weaker matches are listed below so you can pick one by hand.
   - Or click **Add a column pair** and choose both columns yourself.
6. Click **Save changes**.

If no join columns are set, links come from the tables' declared keys, if they have any. If the check finds nothing, it says "No matching columns found in the data."

> **Note:** **Suggest from data** appears once the entity has been saved. For a new entity, save it first, then edit it again to suggest joins.

## Add an entity

1. Click **Add entity** in the header.
2. Under **Start from**, choose:
   - **Blank** to type everything yourself.
   - **Asset**, then **Choose an asset** and **Choose a table**, to fill the entity from one of the product's tables ("Filled from … Review before saving.").
   - **Connection** to pick a table from a connection.
3. Review the name, attributes and relationships, then click **Save changes**.

## Delete an entity

In the entity editor, click **Delete entity**, then click it again to confirm. Its relationships are deleted with it.

## Build the ontology from a file

To reuse an existing model, click **Import** in the header. In **Build the ontology from a file**, choose a valuepulse export of another product or an OWL model (`.json`, `.ttl`, `.owl`/`.rdf`, `.jsonld`). valuepulse matches the file's classes to this product's tables and shows how many entities, relationships and rules it kept. Adjust the **Table in this product** for each **Entity in the file**, or choose **Skip (no table)**, then click **Build ontology**. The result is a draft to review and certify.

> **Note:** Importing replaces the current ontology. Export the current one first if you want a copy.

## Related

- [Certify the ontology](certify-the-ontology.md)
- [Explore the ontology graph](explore-the-ontology-graph.md)
- [Ontology overview](index.md)

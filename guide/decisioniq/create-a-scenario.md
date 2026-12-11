---
title: "Create a scenario"
description: "Start a new DecisionIQ scenario from a template and check which tables and columns it reads."
---

A scenario starts from a template that describes one kind of decision. DecisionIQ matches the template's data to the entities of your certified ontology, so most of the mapping is filled in for you.

## Before you start

- You need a 360 data product whose ontology is certified. Products with a draft ontology or no ontology appear greyed out in the picker.
- You need read access to that data product.

## Steps

1. Select **DecisionIQ** in the top bar.
2. Select **New scenario**.
3. In the **New scenario** dialog, find your product under **Certified data products**. Use **Search products…** to filter the list.
   - Products that are not ready are listed under **Not certified yet (n)**. Each shows **Ontology not certified** or **No ontology**.
4. Select the product, for example **US Airline Operations 360**. The page **What do you want to decide?** opens with one card per template.
5. Read each card:
   - The category (for example **Airline operations** or **Workforce**) and the problem type, **LP** or **MIP**.
   - A line such as **2 of 2 required datasets found in the ontology**. A full match has a check mark and a highlighted button.
6. Select **Create scenario** on the template you want, for example **Airline disruption recovery**.
7. The scenario opens on the **Setup** view. Change the name at the top if you want, for example "Florida hurricane – Tampa ground stop".

![Template gallery with how many required datasets each template found and Create scenario buttons](../images/decisioniq/create-a-scenario-1.webp)

## Check the data mapping

Under **Data from the ontology**, each dataset the template needs (for example **Flights**, **Aircraft**, **Airports**, **Disruptions**, **Cost policy**) has its own card.

1. Check **Ontology entity**. Datasets marked **optional** can be set to **Not used**.
2. For each **Field**, check the column. The **Source** column shows the table and column the number comes from.
   - Columns under **Ontology properties** are certified. Columns under **Other columns of the table** are marked **column only**.
3. If you see "n bound columns are not properties of the certified ontology yet", select **Add them to the ontology**. This adds the columns as properties and returns the ontology to draft. Someone must review and certify it again before you can run.
4. To use only some rows, open **Which rows** on the card and select **Add filter**. Pick a **Column**, a **Condition** and a **Value** (or **From** / **To** for a range). Only rows matching all filters are used.
5. Select **Save**.

> **Note:** **Run** stays disabled with the message "Bind every required dataset and field first." until every required dataset and field has a column.

![Setup view with the Flights dataset card showing Field, Column and Source, and the Ontology entity picker](../images/decisioniq/create-a-scenario-2.webp)

## What happens next

The scenario appears on the **DecisionIQ** page under its product. Next, [set the objective and targets](set-the-objective-and-targets.md) and [set costs, what-if levers and the solver](set-costs-levers-and-solver.md), or go straight to [Run a scenario](run-a-scenario.md) with the template defaults.

## Related

- [DecisionIQ overview](index.md)
- [Ontology](../ontology/index.md)

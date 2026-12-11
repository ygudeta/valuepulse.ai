---
title: "DecisionIQ"
description: "Plan decisions with optimisation scenarios that run on the certified ontology of a data product."
---

DecisionIQ answers "what should we do?" questions, such as how to re-plan a disrupted flying day or how to staff next week's shifts. You build a scenario from a template, it reads its numbers from a data product's certified ontology, and a solver finds the best plan within your costs, targets and rules.

## Where to find it

Select **DecisionIQ** in the top bar. The tooltip reads "Optimize decisions (what-if, LP/MIP) on certified data products".

From a 360 data product, the **⋯** menu has **Open in DecisionIQ**, which opens DecisionIQ on that product.

> **Note:** You only see **DecisionIQ** if your role can read product ontologies. If it is missing from your top bar, ask your company admin. See the [Admin guide](../admin/index.md).

![DecisionIQ scenario list in list view with the Scenarios and Runs tabs](../images/decisioniq/index-1.webp)

## What you need before you start

- A **360 data product** with an **ontology**. See [Ontology](../ontology/index.md) and [Data products](../data-products/index.md).
- The ontology must be **certified** before you can run a scenario. You can create and set up a scenario on a draft ontology, but **Run** stays disabled until someone certifies it.
- Access to the data product itself. Sharing a scenario never gives anyone access to data.

## Browse scenarios

The **DecisionIQ** page has two tabs: **Scenarios** and **Runs**.

On **Scenarios**:

- Filter with **All**, **Mine**, **Shared with me**, **Run** and **Never run**.
- Type in **Search scenarios…**, pick a template chip, or pick a product in **All data products**.
- Switch between **List** and **Grid**. Your choice is remembered in this browser.
- The list shows **Name**, **Data product**, **Last result** (with the change **vs baseline**), **Recent runs**, **Runs on**, **Owners** and **Modified**. A running scenario shows **Running** and its current phase.
- Hover a row for the share icon and, if you own the scenario, the delete icon.

## Key ideas

| Term | Meaning |
|---|---|
| Scenario | One saved decision problem: a template, its data mapping, objective, costs, levers and solver settings. |
| Template | A ready-made optimisation model, such as **Airline disruption recovery**, **Crew recovery**, **Shift scheduling** or **Supply network re-plan**. |
| Run | One solve of a scenario. Each run keeps its result, so you can go back and compare. |
| Baseline | What happens if nothing changes (for example, the original plan). Results are always shown against it. |
| LP / MIP | Linear program (continuous decisions) or mixed-integer program (yes/no and whole-number decisions). Each template shows which one it is. |
| What-if lever | A setting you change to test a situation, such as "Extend every ground stop by" 120 minutes. |
| Decision rule | An operating rule every plan must respect, such as a crew rest limit. Rules are stored and certified with the ontology. |

## Tasks

1. [Create a scenario](create-a-scenario.md)
2. [Set the objective and targets](set-the-objective-and-targets.md)
3. [Set costs, what-if levers and the solver](set-costs-levers-and-solver.md)
4. [Add decision rules](add-decision-rules.md)
5. [Run a scenario and read the results](run-a-scenario.md)
6. [Check how a plan was computed](check-how-a-plan-was-computed.md)
7. [Find and compare runs](find-and-compare-runs.md)
8. [Share a scenario](share-a-scenario.md)
9. [Publish a plan](publish-a-plan.md)
10. [Manage solvers](manage-solvers.md) (company admins)

## Related

- [Key concepts](../get-started/key-concepts.md)
- [PulseIQ](../pulseiq/index.md): ask a DecisionIQ question in chat and open the suggested what-if.
- [Troubleshooting](../troubleshooting.md)

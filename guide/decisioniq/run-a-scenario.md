---
title: "Run a scenario and read the results"
description: "Solve a scenario, follow its progress, and read the plan against the baseline."
---

A run reads the scenario's columns from the source, builds the optimisation model and solves it. The result compares the optimised plan with the baseline, which is what happens if nothing changes.

## Before you start

- The product's ontology must be certified. If it isn't, the scenario shows "The ontology is not certified…" and **Run** is disabled.
- Every required dataset and field must have a column. See [Create a scenario](create-a-scenario.md).
- You need **Owner** or **Can run & edit** access. With **Can view** access, **Run** shows "View only: ask the owner for run access".

## Steps

1. Select **DecisionIQ** in the top bar and open the scenario.
2. Select **Run**. Unsaved changes are saved first.
3. A **Running** banner shows the current phase (for example "Reading Flights from …", then building and solving), who started it and the elapsed time. You can leave the page: the run keeps going.
4. When the run finishes, the page switches to **Results** by itself.

Only one run of a scenario can go at a time. If a colleague (or PulseIQ) runs the scenario while you have it open, you see **New run.** with **Show it** when you come back to the tab.

![Running banner with the elapsed time, the phase and the 4-step progress bar](../images/decisioniq/run-a-scenario-1.webp)

## Read the results

From top to bottom, the **Results** view shows:

| Part | What it tells you |
|---|---|
| Header | **Run** date **by** person, the ontology version used, and the status badge. |
| Status badge | **Optimal** (proven best plan), **Best found in the time limit** (a good plan, not proven best), or **Failed**. |
| Headline | The objective (for example **Total disruption cost**), the plan's value, **instead of** the baseline, and **saves** the difference and percentage. |
| Objective report | The mode you chose and each target with its **achieved** value. |
| KPI tiles | Each measure for the plan, the change marked **better** or **worse**, and **If nothing changes:** the baseline value. |
| **What the plan does** | Plain-language points about the plan. |
| Charts | Depend on the template. Airline recovery shows a timeline per aircraft with **Flies as planned**, **Moved to this aircraft**, **Delayed** and **Out of service (AOG)**. |
| Tables | One tab per output table (for example flight decisions or the roster), with row counts. Large tables show "Showing n of m rows". |
| **Assumptions used** | Every cost and lever with its value and where it came from (**Set by you**, from data, or **Template default**). |
| **Data checks** | Checks on the input data, each with a pass or warning icon. |

Warnings from the solver appear in a yellow box above the charts.

![Results view with the run timeline, the headline saving and the KPI tiles](../images/decisioniq/run-a-scenario-2.webp)

## What-if versus optimisation

- **Optimisation** finds the best plan for the situation in your data. The baseline is the plan as it stands.
- A **what-if** changes the situation first, using **What-if levers** (for example, a longer ground stop), then optimises again. Compare the what-if run with the normal run to see the cost of the change. See [Set costs, what-if levers and the solver](set-costs-levers-and-solver.md).

## LP and MIP

The template badge next to the scenario name shows **LP** or **MIP**:

- **LP** (linear program): continuous decisions, such as how many units to ship on a lane. Solves fast and proves the optimum.
- **MIP** (mixed-integer program): yes/no and whole-number decisions, such as cancel a flight or assign a shift. May stop at the time limit with **Best found in the time limit**. Raise **Time limit** or **Accepted optimality gap** if runs take too long.

## Go back to an earlier run

**Run history** at the bottom lists every run with its time, who ran it, its status and its objective value. Select a row to open that run.

## Related

- [Check how a plan was computed](check-how-a-plan-was-computed.md)
- [Find and compare runs](find-and-compare-runs.md)
- [Publish a plan](publish-a-plan.md)

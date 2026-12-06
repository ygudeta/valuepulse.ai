---
title: "Set the objective and targets"
description: "Choose what the plan should optimise and the limits every plan must respect."
---

The objective tells the solver what "best" means for this scenario. Targets are hard limits on outcomes, such as "flights cancelled ≤ 2". Both are on the scenario's **Setup** view, in the **Objective** section.

## Before you start

- Open the scenario: select **DecisionIQ** in the top bar, then select the scenario.
- You need **Owner** or **Can run & edit** access to the scenario. With **Can view** access the fields are read-only. See [Share a scenario](share-a-scenario.md).

## Choose an objective mode

Under **Objective**, pick one of three modes.

| Mode | What it does |
|---|---|
| **Lowest** + the template's main measure (for example **Lowest total disruption cost**) | Weighs every outcome with the costs on the page. Change a cost to change the trade-off. This is the default. |
| **Optimize one KPI** | Makes one outcome as good as possible, whatever it costs (within the targets). Pick the KPI from **Choose a KPI…**, for example **Flights cancelled** or **On-time flights (A15)**. |
| **Priorities** | Gets the best possible value on the first KPI, then the second without giving up the first, and so on. |

For **Optimize one KPI** and **Priorities**, ties are broken by cost, so among equally good plans the cheapest wins.

### Set priorities

1. Select **Priorities**.
2. Pick the first KPI from **Choose a KPI…**.
3. Select **Add priority** for each further KPI.
4. In **may give up**, enter how much (in %) a KPI may get worse to improve the ones below it. Enter 0 to keep its best value.
5. Use **Move up** and **Remove** to reorder or drop a priority.

## Add targets

Targets apply in every mode.

1. Under **Targets**, select **Add target**.
2. Pick a KPI, choose **≤** or **≥**, and enter a value. Example: **On-time flights (A15)** ≥ 80.
3. If the scenario has run before, **Last run:** offers quick values:
   - **baseline** or **plan** uses that run's value (rounded) as the target.
   - **stretch 5%** sets a target 5% better than the last plan. The solver either meets it or reports the scenario as infeasible.
4. If you have no run yet, select **Measure now**. It runs the scenario once with the targets that already have a value, then fills the empty targets from the plan it finds. You stay on the page.
5. Select **Save**.

> **Note:** Strict targets can make a scenario impossible. If a run reports it as infeasible, loosen a target (for example on-time ≥ 80% instead of ≥ 85%) and run again.

![Objective section in Priorities mode with two priorities and two targets](../images/decisioniq/set-the-objective-and-targets-1.webp)

## What happens next

After a run, the **Results** view repeats the objective you chose and shows each target as **achieved** with its value. See [Run a scenario and read the results](run-a-scenario.md).

## Related

- [Set costs, what-if levers and the solver](set-costs-levers-and-solver.md)
- [Add decision rules](add-decision-rules.md)

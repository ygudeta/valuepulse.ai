---
title: "Set costs, what-if levers and the solver"
description: "Change the cost assumptions, test what-if situations, and choose the data engine and solver for a scenario."
---

Below the objective on the **Setup** view are the numbers the model uses (**Costs**), the settings you change to test situations (**What-if levers**), and how the scenario reads data and solves (**Engine & solver**).

## Before you start

- Open the scenario on its **Setup** view.
- You need **Owner** or **Can run & edit** access to the scenario.

## Change costs

Each cost shows where its value comes from, under the field:

| Label under the field | Meaning |
|---|---|
| **From data: table.column** | Read from your data, for example the cost policy table. The field shows **From data** as placeholder. |
| **Template default** | The template's built-in value, shown as placeholder. |
| **Chosen automatically** | The model picks a value. |
| **Set by you** | You typed a value. Select the **×** button (**Use the default**) to go back. |

Example costs for **Airline disruption recovery**: **Delay cost per passenger-minute**, **Cancellation cost per passenger**, **Fleet-type swap cost**, **Out-of-position cost per aircraft**.

## Test a what-if

What-if levers change the situation, not the prices. Examples:

| Template | Levers |
|---|---|
| Airline disruption recovery | **Maximum delay**, **Default turn time**, **Extend every AOG by**, **Extend every ground stop by** |
| Shift scheduling | **Minimum rest between shifts**, **Max working days per week**, **Demand change**, **Unplanned absence** |

1. Enter a value, for example **Extend every ground stop by** = 120 (min).
2. Select **Run**. Unsaved changes are saved first.
3. Compare the new run with the previous one. See [Find and compare runs](find-and-compare-runs.md).

> **Note:** To keep the original scenario unchanged, create a second scenario from the same template for the what-if, and name it clearly (for example "Hurricane +2 h").

If PulseIQ suggested a what-if in chat, its link opens the scenario with a **What-if from PulseIQ** banner. The values are filled in but not saved. Review them, then select **Run**.

![Costs and What-if levers sections with Extend every ground stop by set to 120 minutes by you](../images/decisioniq/set-costs-levers-and-solver-1.webp)

## Choose the engine and solver

Under **Engine & solver**:

1. **Data engine**: **Compute pushdown (source warehouse)** runs the query on the source's own compute and reads only the columns the scenario uses. Lakehouse sources (Databricks, Snowflake, BigQuery) can also offer a composable engine that reads Iceberg tables (for example a Spark, Trino or DuckDB engine). Operational databases (SQL Server, Oracle, MySQL) always use compute pushdown; a note under the field says so.
2. **Solver**: **HiGHS** is the default. Other solvers appear when your company has them set up (for example **COIN-OR CBC**, **OR-Tools · SCIP**, **Gurobi**). Solvers marked **not set up** can't be chosen. **Compare all solvers** runs every available solver and keeps the best plan.
3. **Time limit** (s): the longest the solver may search, from 1 to 300 seconds.
4. **Accepted optimality gap** (%): 0 proves the best plan. A higher value stops sooner with a plan within that percentage of the best.
5. Select **Save**.

Company admins can add solvers with **Manage solvers** under the **Solver** field. See [Manage solvers](manage-solvers.md).

## Related

- [Set the objective and targets](set-the-objective-and-targets.md)
- [Run a scenario and read the results](run-a-scenario.md)

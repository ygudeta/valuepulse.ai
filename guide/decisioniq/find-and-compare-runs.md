---
title: "Find and compare runs"
description: "Find any run across your scenarios and compare 2 to 4 runs side by side."
---

The **Runs** tab on the DecisionIQ page lists the runs of every scenario you can open. From there you can put 2 to 4 finished runs side by side, for example a base plan and a what-if.

## Before you start

You need at least **Can view** access to the scenarios whose runs you want to see.

## Find a run

1. Select **DecisionIQ** in the top bar.
2. Select the **Runs** tab.
3. Narrow the list:
   - Status tabs: **All**, **Succeeded**, **Failed**, **Running**.
   - **Run by me** shows only your runs.
   - The scenario menu (**All scenarios** by default) shows one scenario's runs.
   - **Search runs, scenarios, run ID…** matches text.
   - The refresh button (**Re-check**) reloads the list.
4. Each row shows **Started**, **Name** (scenario, product and run ID), **Last result** with the change **vs baseline**, **Solver**, **Runs on**, **Duration** and **Run by**. A publish icon means the run was published.
5. Select a row to open that run in its scenario.

The **Scenarios** tab also has a **Recent runs** column with the status of the last five runs.

![Runs tab with status tabs, the run list and the Compare button](../images/decisioniq/find-and-compare-runs-1.webp)

## Compare runs

1. On the **Runs** tab, select **Compare**. The toolbar shows "Pick 2 to 4 runs to compare".
2. Tick 2 to 4 runs. Running and failed runs can't be picked. The first run you pick is **A**.
3. Select **Compare n**. Select **Cancel** to stop picking.

**Compare runs** shows:

- One card per run. Select **Open this run** to jump to it.
- A chart of the objective, with **Baseline** and **Optimized plan** for each run on one scale.
- A table of every **Measure**, with each run's value **vs A** (or **Same as A**).
- **What was different**: only the settings, **Engine** and **Solver** that differ between the runs. If nothing differs, it says "Same settings, engine and solver in every run."

Select **Runs** at the top left to go back to the list. The comparison has its own link, so you can send it to a colleague who has access to the scenarios.

![Compare runs with two run cards, the objective chart and the measures table](../images/decisioniq/find-and-compare-runs-2.webp)

## Example

Maya Chen runs "Florida hurricane" and a copy with **Extend every ground stop by** = 120 min. Comparing the two shows how much more the longer storm costs and how many more flights it cancels, and **What was different** lists the ground-stop lever.

## Related

- [Run a scenario and read the results](run-a-scenario.md)
- [Set costs, what-if levers and the solver](set-costs-levers-and-solver.md)

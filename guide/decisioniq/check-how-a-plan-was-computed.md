---
title: "Check how a plan was computed"
description: "Trace a run's numbers back to source columns, see where the time went, and inspect the model the solver received."
---

Every run keeps a record of what it read, how big the model was and how the solver performed. Use it to explain a plan to a colleague or to find out why a run was slow.

## Before you start

Open a scenario and select **Results**, or open a run from **Run history**. You need at least **Can view** access to the scenario.

## See where the time went

**Run timeline** splits the total time into **Read inputs**, **Build model**, **Solve** and other work (checks and results):

- **Read inputs**: how many reads and rows.
- **Build model**: the number of variables and constraints, and either "n integer variables (MIP)" or **Continuous (LP)**.
- **Solve**: the solver time. With **Compare all solvers** it shows "n solvers compared · kept `solver`".
- **Output rows**, and **Published to `table`** or **Not published yet**.

![Run timeline bar with Read inputs, Build model, Solve and Output rows](../images/decisioniq/check-how-a-plan-was-computed-1.webp)

## Compare solvers

When the scenario's solver is **Compare all solvers**, **Solver comparison** lists each solver with **Status**, objective, **vs kept**, **Time** and **Details**. DecisionIQ keeps a proven optimum first, then the best objective, then the fastest; that row shows **Kept**.

With an **Accepted optimality gap** above 0%, solvers can return different good plans. Set the gap to 0% to make them all prove the true optimum. Solvers that didn't run are listed after **Not run:**.

## Trace every number to its source

**How this was computed** lists each step of the run:

1. Each read step shows the fields and the columns they came from, as `Field ← column`, marked with the ontology property or **column only**.
2. Select **Show SQL** to see the exact query sent to the source. Select **Hide SQL** to close it.
3. Check and solve steps show their details, row counts and times.

## Inspect the model

**Model & code** shows the optimisation model as the solver received it, grouped by the line of template code that built each constraint:

- The table lists **Constraints**, **Code that adds them** and an **Example (as sent to the solver)**.
- Select a code line (**Show this line in the template code**), or **Template code**, to open the Python (PuLP) template with the constraint lines highlighted. Use **Copy** to copy it.
- Download the model as **.lp** (the objective and every constraint as readable algebra) or **.mps** (load the same model into Gurobi, CPLEX, CBC or another solver).

## Related

- [Run a scenario and read the results](run-a-scenario.md)
- [Manage solvers](manage-solvers.md)

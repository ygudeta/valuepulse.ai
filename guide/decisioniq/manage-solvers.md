---
title: "Manage solvers"
description: "See which solvers DecisionIQ can use, and add a Gurobi licence or an NVIDIA cuOpt GPU solver for your company."
---

DecisionIQ comes with open-source solvers. Company admins can add commercial or GPU solvers, which then appear in every scenario's **Solver** list.

## Before you start

- Anyone can open the solver list. Only company admins can upload licences or change servers.

## Steps

1. Open any scenario on its **Setup** view.
2. Under **Engine & solver**, select **Manage solvers** below the **Solver** field. The **Solvers** dialog opens.
3. Each solver shows **Ready** or **Not set up**.
4. To use Gurobi, under **Gurobi licence** select **Upload gurobi.lic**. Use a Web License Service (WLS) licence, or a token / compute server licence. Node-locked licences can't be used. The licence is stored encrypted. Use **Replace licence** to change it.
5. To use a GPU solver:
   - **NVIDIA cuOpt on Databricks** runs cuOpt as a serverless GPU job in a Databricks workspace, using a Databricks connection's access. In the first list pick the Databricks connection (or **Off**); in the second pick the GPU, **A10 · 24 GB** or **H100 · 80 GB**. These two choices save as soon as you pick them. The GPU solve takes seconds, but starting the job adds a few minutes, so it pays off on large models.
   - **NVIDIA cuOpt server**: enter the address of a cuOpt server running on an NVIDIA GPU machine.
6. For the cuOpt server address, select **Save**. Then select **Done**.

![Solvers dialog with Ready and Not set up badges and the Gurobi licence section](../images/decisioniq/manage-solvers-1.webp)

## What happens next

The solver becomes available in **Solver** for every scenario. Choose **Compare all solvers** in a scenario to run every available solver and keep the best plan. See [Check how a plan was computed](check-how-a-plan-was-computed.md).

## Related

- [Set costs, what-if levers and the solver](set-costs-levers-and-solver.md)
- [Admin](../admin/index.md)

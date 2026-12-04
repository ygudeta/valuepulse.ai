---
title: "Share a scenario"
description: "Give colleagues view or run access to a DecisionIQ scenario, or open it to everyone who uses the data product."
---

Each scenario has its own access list. You can add people by name, and set what everyone with access to the data product may do with it.

## Before you start

- Only the scenario's owner (the person who created it) or a company admin can change who has access. Others can open the dialog to see who has access.
- Sharing never opens data: people still need access to the data product. Publishing still needs Write Back on the source.

## Access levels

| Level | What the person can do |
|---|---|
| **Can view** | See the setup, results and run history. |
| **Can run & edit** | Also change levers and objective, run and publish. |
| **Owner** | Everything, including sharing and deleting the scenario. |

New scenarios are open to **Anyone with product access** at **Can view**.

## Steps

1. Open the scenario and select **Share** in the header. On the DecisionIQ list you can also use the share icon on a scenario row (**Share scenario**).
2. In **Add people by name or email**, type a name, for example "Daniel Okafor", and pick the person.
3. Choose **Can run & edit** or **Can view**, then select **Share**.
4. Under **General access**, choose:
   - **Only people added**: only you, the people above and company admins can open it.
   - **Anyone with product access**, then **Can view** or **Can run & edit** for everyone who can use the product.
5. Changes save by themselves (**Saving…**, then **Saved**). Select **Done**.

Under **People with access**, each person shows **Opened** or **Not opened yet**. Use **Remove access** to take someone off. **Copy link** copies the scenario's link.

[//]: # "screenshot: /decisioniq/:id/:scenario — Share scenario dialog with People with access and General access"

## What the other person sees

- The scenario appears on their DecisionIQ page under **Shared with me**, with a **Can view** or **Can run & edit** badge.
- With **Can view**, the scenario opens with a **View only.** banner, and **Run** says "View only: ask the owner for run access".
- On your own list, a share badge shows how many people you shared with.

## Related

- [Find and compare runs](find-and-compare-runs.md)
- [Publish a plan](publish-a-plan.md)
- [Admin](../admin/index.md)

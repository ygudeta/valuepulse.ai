---
title: "Define and run actions"
description: "Set up governed changes to an ontology's data, request one on a row, and approve, decline or undo it."
---

Actions are governed changes to the data: requested on a row, approved by the product's owners, written to the source table, and undoable. For example, an operations analyst can request to set an aircraft's `status` to `grounded`, and the product's owner approves it.

> **Note:** An applied action changes the row in your source system (warehouse or database), not just in valuepulse. The connection's account must be allowed to update that table.

## Before you start

- To define action types, and to approve, decline or undo requests, you need the **Edit product** permission. Only the product's owner, custodians or approvers can decide, and never on their own request.
- To request an action on a row, you need **Query data** on the product.
- Open the ontology: **Products** › the 360 product's **⋯** menu › **Ontology**. Click **Actions** in the header. A badge shows how many requests are waiting.

## Define an action type

1. In the **Actions** panel, open the **Action types** tab.
2. Click **New action type**.
3. Fill in:
   - **Entity**: the entity whose rows the action changes, for example **Aircraft**.
   - **Name**: for example `Ground aircraft`.
   - **Description**: what it is for. Requesters see it.
   - **Column it changes**: for example `status`.
   - **Allowed values (comma separated, optional)**: for example `active, grounded, maintenance`. Leave empty to allow any value.
   - **Needs approval by the product's owner**: leave on for changes that need a second pair of eyes. Off means the change applies at once.
4. Click **Save changes**. You see "Action types saved."

Each action type in the list shows its entity, column and whether it **needs approval** or **applies at once**. Click the bin icon to remove it.

![Actions dialog on the Action types tab with a new action type for Flight that changes the cancelled column](../images/ontology/define-and-run-actions-1.webp)

## Request an action on a row

1. Click the entity in the graph and open its **Data** tab.
2. Click ⚡ on the row you want to change and pick the action, for example **Ground aircraft**.
3. In the form, each field shows the current value ("now: active"). Choose or type the new value.
4. Under **Why (shown to the approver)**, explain the change, for example "Bird strike inspection at DEN".
5. Click **Request change** (or **Apply change** if the action needs no approval).

If the action needs approval, you see "Sent for approval. The product's owner has been notified." Only one request per row can wait at a time.

## Approve, decline or undo

1. Open **Actions** and stay on the **Requests** tab. Waiting requests are listed first, with who asked and when.
2. Optionally type a **Note to the requester (optional)**.
3. Click **Approve** to write the change to the source, or **Decline**.
4. To reverse an applied change, click **Undo**. Undo is refused if someone changed the same row since, so it never overwrites another change.

Each request shows its status: **Waiting for approval**, **Applied**, **Declined**, **Failed** or **Undone**, who decided, and **What ran**.

## Related

- [Set up automations](set-up-automations.md): propose actions automatically when a condition is met.
- [Explore the ontology graph](explore-the-ontology-graph.md)
- [Ontology overview](index.md)

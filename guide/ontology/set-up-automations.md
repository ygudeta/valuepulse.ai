---
title: "Set up automations"
description: "Watch an ontology's data on a schedule, email people when a condition is met, and optionally propose an action."
---

An automation watches the data and tells people, or proposes an action, when a condition is met. For example: "Email the duty manager when more than 100 flights departing today are cancelled for weather."

## Before you start

- You need the **Edit product** permission on the 360 product to create, change, pause or delete automations.
- Automations run as the person who created them, with that person's access to the data.
- To propose an action, the action type must already exist. See [Define and run actions](define-and-run-actions.md).
- Open the ontology: **Products** › the 360 product's **⋯** menu › **Ontology**. Click **Automations** in the header.

## Create an automation

1. In the **Automations** panel, click **New automation**.
2. Enter a **Name**, for example `Weather cancellations today`.
3. Under **Watch**, pick the entity, for example **Flight**.
4. Under **Check every**, choose how often it runs: from 5 min to 1 day.
5. Under **Which rows**, click **Add filter** to narrow the rows. Pick a **Column**, an operator (`=`, `!=`, `in`, `not_in`, `>`, `>=`, `<`, `<=`, `between`) and a value. Dates can be relative: `today`, `today-1`, `today+7`. For example: `cancellation_code = B` and `flight_date = today`.
6. Under **Measure**, choose what to compute: **Number of rows**, or **Distinct values of**, **Sum of**, **Average of**, **Minimum of** or **Maximum of** a column.
7. Under **Alert when it is**, choose a comparison and a threshold, for example `>` `100`.
8. Under **Notify**, choose **Once, when it becomes true** or **On every check while true**.
9. Under **Email**, search people by name or email and add them. If you choose nobody, only you are emailed.
10. Optional: under **Then propose an action (optional)**, pick an action type. When the condition is met, valuepulse proposes it on the matching rows for approval.
11. Click **Preview** to check it now. You see, for example, "Right now: 37 from 37 rows, so the condition is not met."
12. Click **Save changes**. You see "Automation saved".

![New automation watching Flight with two filters, Number of rows greater than 100 and one email recipient](../images/ontology/set-up-automations-1.webp)

## Manage automations

Each automation in the list shows a plain-language description of what it checks, its status (**Watching**, **Alerting**, **Error** or **Paused**), and "Last checked …" with the value. Its buttons let you:

- **Run now**: check straight away.
- Edit it.
- **Pause** or **Resume** it.
- Delete it and its history.

## See what happened

Open the **History** tab. Each check shows whether it was **scheduled** or run **by hand**, whether it **Fired** or was **Not met**, who was emailed ("Emailed …"), and whether an action was "Proposed for approval on N rows". Click **Show how** to see how the value was computed.

> **Note:** Proposed actions appear in the **Actions** panel under **Requests**, like any other request. They are requested by the automation, not by a person, so the automation's creator can approve them if they are an owner, custodian or approver of the product.

## Related

- [Define and run actions](define-and-run-actions.md)
- [Explore the ontology graph](explore-the-ontology-graph.md)
- [Ontology overview](index.md)

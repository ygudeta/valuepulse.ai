---
title: "Add decision rules"
description: "Add operating rules, such as crew rest or labor limits, that every DecisionIQ plan must respect."
---

Decision rules are operating limits a plan must never break (or may break at a cost), such as "minimum rest before a duty" or "max working days in a window". They are stored with the product's ontology and certified with it, so every scenario on that product uses the same rules.

## Before you start

- You need permission to update the data product to add or change rules. To use **Save & certify**, you also need permission to certify it. Without these, you can only read the rules.
- Rules are used by the **Crew recovery**, **Shift scheduling** and **Supply network re-plan** templates. **Airline disruption recovery** does not use decision rules.

## Open the rules

1. Open a scenario on the product in **DecisionIQ** (or use **Open in DecisionIQ** in the product's **⋯** menu).
2. Select **Decision rules** in the header, next to the certification line.

The **Decision rules** panel shows whether the rules are **Certified · v`version`** or **Draft**, and how many are **enabled**.

![Decision rules panel with the four ways to add rules and a list of suggested FAA Part 117 rules](../images/decisioniq/add-decision-rules-1.webp)

## Add rules

Pick one of four ways:

| Card | What it does |
|---|---|
| **Suggest from the ontology** → **Suggest rules** | Drafts rules from the packs that fit the ontology's entities, with limits linked to your policy values. |
| **From a policy document** → **From WorkIQ** or **Upload** | Reads a company policy (PDF, Word or text) and drafts its rules, each with the sentence it comes from. Old Word (.doc) files can't be read: save as .docx or PDF. |
| **Add a rule pack** → **Choose an entity** → **Add pack** | Adds a standard pack, for example **FAA Part 117 · flightcrew duty and rest**, **FMCSA Hours of Service · property-carrying drivers**, **Labor policy · hourly workforce (company template)** or **Supply policy · network planning (company template)**. |
| **Custom rule** → **Add rule** | Any rule shape DecisionIQ enforces, with your own limit and conditions. |

Rules from a policy document show **Suggested**. If a quote isn't found word for word in the document, the rule shows **Check quote**: compare it with the policy before you save.

## Edit a rule

For each rule you can set:

- **Name** and **Applies to** (the entity, for example Employee or Crew).
- The limit, as a **Typed value** or **From data**. **From data** reads a column on every run, so the rule follows your policy table.
- **Applies when**: conditions on the entity, for example Role Code is one of SUPERVISOR. Select **Add condition**. Without conditions the rule applies to every record.
- **Severity**: **Hard: never broken** or **Soft: allowed at a penalty**, with a **Penalty per violation**.
- **Citation**, for example the section of the regulation.
- The toggle: **Enabled: DecisionIQ enforces this rule** or **Disabled: not enforced**.

## Save

1. Select **Save & certify** to save the rules and certify the ontology again (entities stay reviewed).
2. If you can't certify, select **Save**. The ontology goes back to draft, and scenarios can't run until someone certifies it.

> **Note:** Rules are checked on every DecisionIQ plan from the next run after certification.

## What happens next

On the next run, the results include an **Ontology rules applied** table with each rule, its citation and limit. Crew plans also show the duties a plan that ignored the rules would have flown illegally.

## Related

- [Run a scenario and read the results](run-a-scenario.md)
- [Ontology](../ontology/index.md)
- [WorkIQ](../workiq/index.md)

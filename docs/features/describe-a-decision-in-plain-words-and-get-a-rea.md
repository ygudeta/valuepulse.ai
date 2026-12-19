# Describe a decision in plain words and get a ready-to-run scenario (A35)

## User need
An operations planner who is not a modeller wants to set up an optimisation by saying what they want ("assign crews to flights at lowest cost, nobody over 9 hours, 12 hours rest"). Today a DecisionIQ scenario starts from a template, with bindings suggested from the ontology, and the planner fills in the rest by hand. The job to be done: get from a sentence to a scenario they can review, trust and run, without writing solver code, and without a constraint disappearing unnoticed.

## Journey
Flow diagram: `.factory/diagrams/user-flow.png`. Screens: `.factory/cuj/cuj.md`.
1. In DecisionIQ (`/decisioniq`) press **New scenario**, choose the data product (existing dialog). The scenario page offers **Describe it in words** next to the template list.
2. Type the request and press **Propose scenario**.
3. If the objective or a key dataset is ambiguous, one short question appears with 2-4 answer buttons. The planner answers once. At most one question is asked per request.
4. The existing scenario editor opens with the proposal filled in: the closest template, data bindings, objective, decision rules. Nothing has run.
5. A **Request review** panel lists every part of the request as exactly one of: **Included** (and where it landed in the editor), **Assumed** (what was assumed and why, editable), **Not included** (the part of the request the template cannot express, with the reason). Panel counts add up to the number of parts found in the request.
6. The planner edits, accepts or deletes any item in the normal editor fields and presses **Save**. Saving never runs the scenario. Assumptions are kept in the saved scenario.
7. The planner presses **Run**, as for a hand-built scenario. Only then does the solver run.
8. A person without manage rights sees the **Describe it in words** option disabled with a plain reason; calling the endpoint directly is refused (403).

Expected at the end: a saved scenario that runs from the same Run button as any other, whose review list still shows what was assumed and what was not included.

## Behaviour rules
- **Template choice.** Only existing templates are used. The closest is chosen and named with a one-line reason. If none fits, no scenario is built and the panel says so (everything listed as Not included). No new template or solver code is ever written.
- **No silent drops.** The request is split into parts (objective, each constraint, each data hint). Every part is shown in exactly one of the three groups. A part the template cannot express is Not included, never omitted.
- **Data the person can read.** Bindings are chosen only from datasets and columns of the selected product that the requesting person can read. A needed dataset they cannot read is shown as Not included ("you cannot read X"), and its name and contents are not exposed beyond that.
- **Ask once.** A question is asked only when the objective or a key dataset has two or more plausible readings. The answer is stored as an Assumed item.
- **Built is not run.** The proposal is saved only on the planner's Save and never starts a run.
- **Rights.** Needs the same right as creating a scenario, plus manage rights on the data product. The option is refused without them.
- **Privacy.** The request text and proposal stay inside the tenant; no personal data is added to logs.

## How this beats the market
1. **Every clause accounted for.** The request is shown part by part as Included, Assumed or Not included, so no constraint is dropped silently.
2. **Vetted templates, no generated solver code.** The scenario is filled into the closest existing, tested template, so a runnable scenario does not depend on model-written logic.
3. **Review in the editor people already use.** Each binding, objective, rule and assumption is a normal editor item to accept, edit or delete. Save never runs; only Run runs.
4. **The agent has no more access than the person.** Only readable datasets are used, and people without manage rights are refused with a plain reason.
5. **One short question, remembered.** At most one question, and the answer is kept as an assumption in the saved scenario.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1-A10). Checked on slot 4 with demo scenarios, `factory-test` scenario names, the owner, and `--as 13` (Bea, no manage rights). No production data needed.

## Metric
Share of described requests that are saved and then run without the planner editing the template choice; share of Not included items per request (shows where templates are missing, to guide template work); time from New scenario to first Run.

## Out of scope
- Writing new solver code or new templates.
- Running the scenario automatically.
- Changing the existing editor layout beyond adding the Request review panel.
- Free-form chat over several turns (one question at most).

## Risk
none. Touches the DecisionIQ scenario service and the scenario page only. No auth, access policy, settings, migrations or deployment changes. Saved assumptions go into the existing scenario document; if that needs a new column it must be flagged as a migration and sent to Atlas.

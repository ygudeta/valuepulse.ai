# Agent budgets and an AI usage page for admins

## User need
An admin needs to see what AI costs, by model, feature, person and agent, and stop a runaway agent. An agent's owner needs to cap what that agent spends each day and month, hear about it before the cap, and ask for more when work is held.

What exists today (read from the code, not assumed):
- AI usage records (`AiUsageRecords`) and the endpoints `GET /aimodels/usage` (grouped, `groupBy`) and `GET /aimodels/usage/summary`, both behind the existing `aimodelsList` permission. No tenant screen shows them, there is no period filter and no CSV.
- A daily budget per agent, kept on the agent's profile (`dailyBudgetUsd`), enforced by `AgentSpend` / `BudgetedAiRuntime`: at the limit an AI call throws "Daily budget reached" (the work fails). There is no monthly cap per agent, no 80% warning to the owner, no waiting state and no way to ask for more.
- The approvals inbox already has the kind `spend`.
- Agent events (`AgentEventService`) queue work for an agent; an agent can be paused.

## Journey
Admin (permission `aimodelsList`, the existing AI Models permission; no new permission):
1. Open Admin, AI usage. The default period is the last 30 days; the filter offers 7 days, 30 days, this month, last month and a custom range.
2. See totals (spend, tokens, requests, requests with unknown cost) and four breakdowns: by model, by feature (the usage record's component), by person and by agent. Each chart has a "Table" toggle showing the same numbers.
3. Rows whose cost cannot be worked out show "Unknown", never 0. Totals say "plus N requests with unknown cost".
4. Choose "Download CSV": the file holds the rows of the breakdown and period on screen, with "unknown" in empty cost cells.

Agent owner (the agent's manager or an admin), on the agent's page (Access, Agents):
5. In "Budget", set a daily and a monthly limit in USD (either can be empty = no limit) and save. The page shows spend so far today and this month, and the state: OK, Warning, Budget reached.
6. At 80% of either limit the owner gets one notification per period ("<Agent> has used 80% of its daily budget: $x of $y"), linking to the Budget panel.
7. At 100% the agent's new events are held, not failed: they show "Budget reached" and run when the budget is raised or the period resets. Work already running finishes.
8. The owner chooses "Ask for more budget", enters an amount and a reason. A request of kind `spend` appears in the approvals inbox. An admin approves (the limit is raised by the approved amount and held events resume) or declines (events stay held; the owner is told).
9. An admin can also pause and resume the agent from its page, as today.

## How this beats the market
1. The agent's owner is told at 80%, in the product, with spend so far and a link to the budget.
2. At 100% new work waits with a visible "Budget reached" status instead of failing or switching the agent off, and resumes after a decision.
3. The owner asks for more through a Spend request in the approvals inbox, so the admin has something to approve and the decision is recorded.
4. Unknown cost is shown as unknown in tables, charts, totals and the CSV, with a count of affected requests; a missing price is never read as zero.
5. One page with model, feature, person and agent, a period filter, a table view for every chart, and a CSV that matches the screen; daily and monthly caps are set per agent on its own page.

## Design notes
- Budgets live in a new table `AgentBudgets` (company, agent user id, daily USD, monthly USD, plus the day and month for which the 80% warning was sent). Additive migration only: one new table, with indexes and foreign keys on it.
- Existing agents that have a `dailyBudgetUsd` on their profile keep working: until a row exists in the new table, that value is the daily limit. Saving the Budget panel writes the new table. The profile value is not deleted.
- Spend is computed from `AiUsageRecords` with the same price rule as today's `AgentSpend` (recorded cost, else catalog price). A record with no recorded cost and no catalog price is "unknown": it adds 0 to the limit check (a limit can only count known cost) but is counted and shown as unknown everywhere on the usage page, and shown on the Budget panel as "N requests with unknown cost".
- Periods are UTC days and calendar months.
- The company-wide monthly agent spend limit that exists today stays as it is.
- Held events: an event is held at enqueue time and at claim time when the agent is at 100%. Resume is automatic when the period resets or a limit is raised.
- Access: reading usage needs `aimodelsList`; setting a budget needs the permission that lets the user edit agents today, or being the agent's manager. A user without these (--as 13) gets 403 on the API and sees no AI usage page or Budget controls. Asking for more is allowed to the agent's owner; approving follows the existing approvals rules.
- Accessibility: charts have a table view; spend state is text as well as colour; the period filter and the toggle work by keyboard.

## Acceptance criteria
See `.factory/acceptance.json`. Each item names the screen where it is seen.

## Metric
Share of agent-days that end in "Budget reached" without anyone knowing (target: none, because the owner is notified at 80% and 100%); time from a Spend request to its decision; number of admin visits to AI usage per week.

## Out of scope
Billing and invoices; model routing changes; changing how a request is priced; per-person or per-model budgets; email or chat delivery of warnings (in-product notification only); deleting the profile `dailyBudgetUsd` value.

## Risk
Needs the owner's approval: a database migration (additive: one new table, so Atlas can approve it under the handbook rule if `migration-check.py` passes) and spend control behaviour (the gate that holds agent work). No auth, secrets, settings or CI changes. No data is deleted.

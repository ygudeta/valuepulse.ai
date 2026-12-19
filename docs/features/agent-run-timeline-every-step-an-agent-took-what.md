# Agent run timeline: every step an agent took, what it touched and what it cost

## User need
An agent's owner or supervisor needs to see why an agent did (or failed to do) something: which calls it made, what each touched, whether it was allowed, what it cost and how it answered. Today the Queue shows the event and its reply, but not the steps in between, so a surprising outcome cannot be explained or fixed.

## Journey
1. Sign in as the agent's owner (or a supervisor) and open the agent page, then the **Queue** tab.
2. Open an event. A **Timeline** section appears in the event detail, with a note "Steps are kept for 30 days".
3. Read the steps in order: **Claimed**, then each tool or API call (target, outcome, duration, rows returned, tokens, cost), any **approval asked** (who answered, result), and the **Reply**.
4. A missing cost or token count reads "Not recorded". Steps that touched an item (document, product, board) show an "Open" link only if the viewer may open that item; otherwise the step shows without a link.
5. Choose **Failed steps only** (a toggle, keyboard operable). Only refused and failed steps stay; the count is announced ("1 of 4 steps shown").
6. Use Tab and arrow keys to move through steps; each step is read out as one sentence by a screen reader.
Expected at the end: the supervisor can say which call was refused, why it ended that way, and what the run cost.

## How this beats the market
1. **Evidence, not self-report.** Steps are recorded on the server from the authenticated call; the agent cannot add, edit or hide a step.
2. **Safe by default.** Only metadata is kept (target, outcome, duration, rows count, tokens, cost): never payload bodies, secrets or result rows, so a business supervisor can read a whole run safely.
3. **People and agent in one sequence.** Approvals asked, who answered, and the reply sit inline with the tool calls, tied to the business audit trail.
4. **Viewer-aware links.** A step links to an item only if the viewer can open it.
5. **Honest and accessible.** "Not recorded" for missing cost or tokens, a failed-steps filter, a stated 30-day window, and a keyboard and screen-reader friendly list written for non-developers.

## Design notes
- New table `AgentRunStep` only (additive migration): id, company id, agent id, event id, sequence number, kind (`claimed`, `call`, `approval`, `reply`), tool name, target kind and id (reference only), outcome (`ok`, `failed`, `refused`), short error code, duration ms, rows returned (count), input and output tokens, cost (nullable), created at.
- Written by the server where an agent's authenticated request is handled (claim, tool or API call, approval request, reply), never from a field the agent sends. Agent-supplied tokens or cost are accepted only through the server's own model call accounting; otherwise null.
- A scheduled cleanup removes steps older than 30 days.
- Read endpoint: steps for an event, allowed for the agent's owner and supervisors of the same company. Per-step links are resolved with the viewer's own access check.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 Timeline appears on an opened Queue event, in order, starting with Claimed and ending with the Reply.
- A2 Each call step shows target, outcome, duration, rows returned, tokens and cost.
- A3 Missing cost or tokens read "Not recorded".
- A4 A refused call appears as a refused step with its reason code.
- A5 "Failed steps only" filter works and announces the count.
- A6 An approval step shows who answered and the result.
- A7 Steps come from the server: a claim made by the agent in a request body creates no step.
- A8 No payload bodies, secrets or result rows are stored (checked in the table).
- A9 Link to an item is shown only if the viewer can open it.
- A10 A user without access to the agent gets no timeline (403/404).
- A11 Steps older than 30 days are removed.
- A12 Timeline works by keyboard and exposes proper roles and labels.
- A13 Migration adds a new table only (migration-check passes).

## Metric
Share of agent events with a failure or refusal that the owner opens the Timeline for, and the fall in repeated failures of the same agent and target within 7 days after viewing.

## Out of scope
Replaying calls, model reasoning text, payload or result viewing, export, cost budgets and alerts, steps older than 30 days.

## Risk
Additive migration (new table only, qualifies for Atlas approval via `tools/migration-check.py`). Touches access checks for who may read steps (reviewed for security), but no auth, settings, CI or data deletion of existing data; the 30-day cleanup deletes only rows of the new table.

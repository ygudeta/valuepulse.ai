# PulseIQ checks its own numbers and asks when a question is ambiguous

## User need
Any business user asking PulseIQ a data question such as "top customers last quarter" needs to be sure the number answers the question they meant. Today PulseIQ silently picks one reading of "top" (by revenue, by order count?), of "last quarter" (calendar or fiscal; order date or ship date?) and of the grain (per customer or per account), and nothing tells the user whether a join inflated the total. The user should be asked only when the readings really give different results, see what was assumed, and see whether a second method agrees.

## What exists today (read first; this feature extends it)
- `ClarificationTool` and `AmbiguityResolutionTool` (`backend/Valuepulse.Backend.Agents/Tools`) only run when SQL generation fails or the request is vague. They offer "try asking" follow-up questions, not result-aware choices, and nothing is remembered.
- `AnswerBasis` / `AnswerFigures` / `AnswerFiguresCheck` (`Pipeline/`) already hold the metric, entity, assumptions (plain text) and warehouse-computed totals; `SqlAgent` computes them over the full result.
- Traceable numbers (`TraceableNumber.tsx`, `docs/features/traceable-numbers.md`) give each figure a provenance popover.
- Follow-up questions keep filters (`docs/features/followup-keeps-filters.md`).

## Journey (critical user journey; screens in `.factory/cuj/cuj.md`)
1. Open PulseIQ, pick the superhero product and ask: `top superhero publishers by total power last quarter` style questions are used for tests; the user-facing example is "top customers last quarter" on any product with two real readings.
2. The question has two or more readings that give different results (for example "top" by revenue or by order count). PulseIQ shows a short card, "Which did you mean?", with one button per reading and the value or leader each would give. It still shows its best-guess answer beneath, marked "Assuming: ...", so the user is never blocked.
3. The user clicks one button. The answer reruns with that reading. The choice is remembered for the rest of the thread: the same ambiguity is not asked again, and follow-up questions use it.
4. Under the answer, assumption chips show period ("Last quarter: Jul-Sep 2026"), filters, metric definition ("Revenue = sum of order total") and grain. Each chip opens a small editor; changing it reruns the answer and the new value sticks for the thread.
5. For totals, rankings and rates, a check runs after the answer is shown (never blocking it). A badge appears: "Checked" when an independent query or reconciliation agrees, or "Differs by X" with the reason ("parts sum to 1,204 but the total is 1,530: the join to `powers` repeats each hero").
6. The user opens the badge to see what was compared (the second method, both numbers, and row counts).

Expected at the end: the user chose a reading once, saw and edited the assumptions, and saw "Checked" or a reasoned "Differs by X" next to the number.

## Design notes for the builder
- **Ask only when it matters.** Build candidate readings from the semantic model (metrics with the same business name, several date fields, several grains). Run each cheaply; ask only when the results differ materially (different leader, or total differing by more than a small tolerance). One sensible reading, or readings that give the same result: do not ask. The question card never blocks: best-guess answer is shown with it.
- **Thread memory.** Store resolved choices per thread (term, chosen reading). Later questions in the thread apply them and show them as chips. A chip edit overwrites the stored choice. Not shared beyond the thread.
- **Chips.** Derived from `AnswerBasis` (extend `Assumptions` from plain text to typed items: period, filter, metric, grain, each with an editable value). Editing sends a structured rerun, not a free-text rewrite.
- **Checks (after the answer, async, never blocking).** (a) Reconciliation: parts sum to the total; row counts. (b) Fan-out: compare the aggregate over the joined result against the same aggregate on the base table at the entity grain; flag when a one-to-many join repeats rows. (c) Independent second query for rankings and rates (e.g. a different formulation of the same metric). Result is `Checked`, `Differs by X` with a one-line reason, or no badge when no check applies. Budget: added work under about 3 seconds; if a check exceeds it, show "Check skipped (took too long)" rather than waiting. The check queries run with the user's own access, read-only.
- **Honesty.** Never show "Checked" when no check ran. If a check cannot run, say so or show nothing. Never change the number to match the check; show both.
- **Privacy.** Check queries and chips use only tables and values the user may access; nothing extra is sent to the model beyond what the answer already sends.
- **Accessibility.** Choice buttons and chips are real buttons, keyboard operable, with names ("Top by revenue, Acme Ltd, 1.2M"); the badge state is text, not colour only; the badge is announced politely (`aria-live=polite`) when it arrives.
- **Tests.** A set of superhero questions (backend, `Valuepulse.Backend.Agents.Tests`): single-reading question (no ask), two-reading question (ask), thread-remembered choice, a total over a join that fans out (the check must flag "Differs by X"), a clean total (the check says Checked), a check timeout (answer still delivered).

## How this beats the market
1. **Asks only when readings really differ**, and shows the value each reading gives, so the choice is informed. It stays silent when there is one sensible reading.
2. **One click, remembered for the thread.** The pick applies to follow-ups; users are not asked the same thing twice.
3. **A second method beside the number.** "Checked" or "Differs by X" with the reason, including join fan-out, computed without delaying the answer.
4. **Assumptions you can edit.** Period, filters, metric definition and grain are chips; changing one reruns the answer and sticks for the thread.
5. **Corrections stay in the thread as visible decisions** that an owner can later promote to a shared definition (follow-up ticket; here the choices are listed and editable in the thread).

## Acceptance criteria
Mirrors `.factory/acceptance.json`. A1-A3 ambiguity ask and memory; A4-A5 no needless ask; A6-A8 chips; A9-A12 checks; A13 latency and non-blocking; A14-A15 access and honesty; A16 accessibility; A17 tests; A18 existing tests and build pass.

## Metric
- Share of answers to totals/rankings/rates that show a Checked or Differs badge (target above 80% where a check applies).
- Share of questions that get a clarification card (should stay low; a card with identical results is a bug).
- Clarification-to-rerun rate and the rate of "Differs by X" answers the user then edits.
- Median added time to a visible answer (target under 0.5 s; check completes within 3 s).

## Out of scope
- Model changes (same models as today).
- Checks on web answers.
- Promoting a thread decision to a shared metric definition (follow-up).
- PulseBI dashboards (PulseIQ only).

## Risk
None expected: no auth, access policy, settings, migrations, CI or deletions. Thread choices are kept with the thread's existing storage; if a new table is needed, it must be an additive migration (owner/Atlas rule) and the ticket's risk will be re-assessed.

# Answer accuracy evals for PulseIQ

## User need
An owner of a data product (anyone who can update it) needs to know that PulseIQ keeps answering the product's key questions correctly as the data, the model and the prompts change. They keep a set of questions with the answer they expect, run the set on demand or on a schedule, and see how the pass rate moves over time, which questions changed, and for every failure the SQL PulseIQ generated next to what was expected.

## What exists today
- `GET/POST /pulseiq/benchmark`, `DELETE /pulseiq/benchmark/{key}`, `POST /pulseiq/benchmark/run?productId=` (`PulseIqController`, `PulseIqFeedbackService`), all limited to people with `productUpdate` on the product.
- A benchmark item holds a question and accepted answer figures (rows, total, highest). A run re-asks each question through the agent and compares figures within 1%. It stores only the **last** status; there is no history, no generated SQL, no expected SQL or tolerance, no schedule and no page of its own (a "Benchmark" tab inside the Monitor panel in `AnswerActions.tsx`).
- This feature extends that store and those endpoints; existing benchmark items keep working and appear as eval questions with expectation type "figures".

## Journey
1. Open the superhero product, then **PulseIQ > Evals** (owner of the product only; others do not see the entry).
2. Click **Add question**. Create three eval questions:
   - Q1 "How many superheroes are there?" with expectation **Value**, expected number and tolerance (absolute or percent).
   - Q2 "Which publisher has the most superheroes?" with expectation **SQL ground truth** (a single read-only SELECT).
   - Q3 a third question of either type (for example a value with a tolerance of 0).
3. Click **Run now**. Rows show *running*, then **pass / fail / error**. Each result shows the question, the expected result, the actual result, and the generated SQL.
4. Click **Run now** again. A **pass rate over time** chart shows two points; a **Changes** list shows questions whose result differs from the previous run (pass to fail, fail to pass).
5. Optionally set **Schedule** (off, daily, weekly). Scheduled runs appear in the same history, marked "scheduled".
Expected at the end: three results with pass/fail and the generated SQL, a history chart with at least two runs, and for any failure the generated SQL beside the expected result.

## Behaviour
- **Expectation types** (one per question): (a) SQL ground truth, executed by the SQL engine against the product's data at run time and compared with the agent's answer figures; (b) expected value with tolerance (absolute or percent, tolerance 0 means exact).
- **Validation:** SQL ground truth must be a single read-only SELECT; anything else is refused with a plain message and nothing is saved. Tolerance must be 0 or more.
- **Run record:** each run stores time, trigger (manual or scheduled), who started it, pass/fail/error counts, and per question: status, actual result, generated SQL, expected result and a one-line reason for a fail. Errors are reported as errors, never as pass or fail.
- **Access:** everything is per product. All endpoints require `productUpdate` on that product and read nothing from other products or companies. Scheduled runs run as the user who set the schedule, and stop (and say so on the page) if that user loses access. Generated SQL and results are shown only to people who can manage the product.
- **History:** kept per product, last 90 runs; older runs are removed.
- **Limits:** at most 50 eval questions per product, one run per product at a time (a second request while running is refused with a clear message).
- **Kindness:** keyboard-usable, labelled controls, chart has a text/table alternative, statuses are never colour-only, works on a narrow screen.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.

## Metric
Share of products with evals that run them at least weekly; and the number of regressions caught (a question moving pass to fail between consecutive runs) per product per month.

## Out of scope
- Letting an AI judge free-text answers; only SQL ground truth or value with tolerance.
- Auto-generating eval questions, auto-fixing failures, or notifying by email/chat.
- Changing how PulseIQ answers questions or the 1% figures comparison for legacy benchmark items.
- Cross-product dashboards.

## Risk
Adds a background scheduled job and new stored collections (not SQL migrations). No auth, access-policy, MFA, secrets, settings, CI or deletion-of-user-data changes; access reuses the existing `productUpdate` check. Executing owner-written SQL is the main hazard: it must be read-only and run through the existing SQL engine under the user's own access. If the build needs a database migration or a change to access policy, it needs owner approval.

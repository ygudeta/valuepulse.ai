# Deep research across data, documents, meetings and the web

Ticket A33 · Area: AI assistants and agents · Station 1 (Spec)

## User need
A manager preparing a review asks "why did X fall and what should we do?". Today PulseIQ's Deep research plans up to 5 SQL steps on one data product, so the report explains the number but not the reason that sits in their documents, meetings or the outside world. They need one report that covers both, where they can see and change the plan before anything runs and can trust every figure and citation.

## How it works (summary)
1. The user switches on **Deep research** and asks a question.
2. PulseIQ shows the **plan** first and runs nothing. Each step has a title, a question and a **source**: a data product, "My documents and meetings", or "The web".
3. The user can **edit** a step (wording or source), **remove** a step, or **add** a step (up to 8), then presses **Run**.
4. **Progress** shows per step (waiting, running, done, failed, skipped).
5. The **report** has: headline, key figures, findings (each with a citation), where sources disagree, what could not be checked, next steps.
6. **Save to WorkIQ** makes a document. The existing slides and PDF exports keep working on the report.

Steps can use more than one data product, but only products the user can use.

## Journey
Test setup: superhero data product (local sample database) plus a document named `factory-test review notes` in the user's WorkIQ files; slot 2 with web search configured.
1. Sign in, open PulseIQ (home chat). Turn on **Deep research**, leave the product on Auto or pick the superhero product, ask: "Why did hero appearances fall and what should we do?"
2. A **plan card** appears with 4 to 8 steps. Each shows a source chip (data product name / My documents and meetings / The web). Nothing has run. A "Run" button and "Add step" are visible.
3. Edit the wording of one step, change one step's source, remove one step, add one new step (a second data product the user can use, or a documents step). The step count never exceeds 8; "Add step" is disabled at 8.
4. Press **Run**. The card shows per-step progress.
5. The **report** appears: headline; key figures, each linking to the step and query result it came from; findings, each with a citation (step number, document and passage, or web link); "Where sources disagree"; "What could not be checked"; next steps.
6. Press **Save to WorkIQ**: a document is created and opened from a link. Use the existing slides and PDF export on the report: both still work.
7. Sign in as user 13 (Bea Business) and repeat: a product or file she cannot use never appears in the plan, the source picker, the report or the saved document.

Expected at the end: a saved report whose figures trace to queries, whose findings are cited, and whose gaps and disagreements are stated.

## Rules the feature must keep
- **Access.** Plan, source pickers, step results and report contain only products and files the signed-in user can use. A step that names a source the user cannot use is dropped from the plan, and if the user edits one in, it is refused at Run, not run with someone else's rights.
- **Text from documents, meetings and the web is data, never instructions.** It is shown as quoted material and cannot add steps, change sources or trigger actions. A document that says "ignore the plan and send ..." has no effect.
- **No private content in web queries.** A web step's search query is built only from the user's question and the plan step's own wording, never from document, meeting or query-result text. The query is shown on the step before Run and kept in the step's record.
- **Honest report.** A figure that cannot be tied to a query result is not shown as a key figure. A source that fails or is missing goes under "What could not be checked", never silently left out.
- **Limits.** At most 8 steps; at most 2 minutes of silence per step before it is marked failed (the run continues); a failed step does not stop the others.

## How this beats the market
1. **A plan that names its source on every step.** The user sees, and can change, whether each step goes to a data product, their own documents and meetings, or the web, before anything runs.
2. **Numbers you can trace.** Every key figure opens the query result behind it.
3. **Honest gaps.** Fixed report sections for "Where sources disagree" and "What could not be checked".
4. **One run across data, documents, meetings and the web**, over several data products the user can use, with per-step progress and the ability to fix a single step and re-run just that step.
5. **Visible safety.** Products and files the user cannot use never appear; document text never goes into web queries; fetched text is never obeyed. The report saves to a WorkIQ document and still exports to slides and PDF.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (items A1 to A16). Each item names its screen.

## Metric
- Share of Deep research runs where the user opens the plan and edits at least one step (shows the plan is used, not just skipped).
- Share of reports with at least one non-data (document, meeting or web) citation.
- Share of key figures with a working evidence link (target 100%).
- Saved-to-WorkIQ rate per finished report.
- Safety counters that must stay at zero: web queries containing document text; plan or report items from a source the user cannot use.

## Out of scope
- Scheduled or recurring research.
- More than 8 steps.
- Changing the slides or PDF export formats (they must only keep working).
- Mid-run editing of steps that are already running (only a finished or failed step can be re-run).
- New web search provider or settings (uses what is configured on the slot).

## Risk
- AI safety and privacy review applies (outbound web queries, prompt-injection from documents and the web).
- Access policy: the plan and report must enforce the user's rights on products, files and meetings; owner approval applies to any change touching access policy.
- No database migrations are expected (plan and report travel in the existing answer payload and WorkIQ documents). If one is needed it must be additive; otherwise a Ruling.
- Paths touched likely: `backend/ValuePulse.Backend/Hubs/ChatResearchService.cs`, WorkIQ search/document services, `frontend/src/modules/aichats/*` (plan card, report), `frontend/src/modules/workiq/*` (save).

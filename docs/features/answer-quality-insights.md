# Answer quality insights: what people ask and where answers fall short

## User need
The owner or data steward of a data product wants to see how people use PulseIQ on it: what they ask most, where answers fell short (no data, low confidence, thumbs-down), and which business terms people use that the glossary does not define. They use this to fix the product (add glossary terms, fix metrics, add data) without reading every conversation.

Market research: `.factory/intel-G6-market.md` was not present when this spec was written, so the "beats the market" section below comes from the product's own strengths, not from a feature matrix. Scout's notes should be checked before build and the section revised if they add something.

## Journey
1. Open the data product "superhero" as a person who manages it (permission `productUpdate`). Open the **Insights** tab.
2. **Top questions**: see the most asked questions and topics for a chosen period (default 30 days), grouped so that near-identical wording counts as one question, with ask counts. Each row has a trend (up, down, steady, new vs the previous period).
3. **No data / low confidence**: see the questions that returned no data or a low-confidence answer, with the reason (no matching metric, empty result, error, low confidence) and how often.
4. **Feedback**: see thumbs-down items with the reader's comment (from `/pulseiq/feedback`), newest first, with a status (new / reviewed).
5. **Glossary gaps**: see terms people used in questions that are not in the product's glossary, with counts and an example question. Choose **Add to glossary** on a term. A glossary entry draft opens, prefilled with the term and an example. Nothing is saved until the owner confirms.
6. Choose a row's link (**Open answer** / **Open thread**) to go to the answer or thread that produced it.
7. Switch the period (7 / 30 / 90 days) and see counts and trends change.

Expected at the end: the owner sees at least one top question, one no-data question, one feedback item with its comment, and one suggested glossary term with a working "Add to glossary" draft, all on the superhero product.

## How this beats the market
1. **Insight to action in one click**: an unknown term becomes a glossary draft right from the list, so the fix happens where the gap is seen.
2. **Privacy by design**: owners see aggregated questions; a person's private thread is never opened by the Insights view unless it was shared. Counts never reveal who asked.
3. **Every number traces back**: each item links to the answer or thread behind it, when the viewer is allowed to open it.
4. **Quality signals in one place**: no-data, low confidence and thumbs-down comments are shown side by side with the questions people ask most, so owners fix what hurts most users first.
5. **Feeds the benchmark**: a feedback item can already become a benchmark question, so a fixed gap becomes a standing test.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. Data comes from existing threads, `PulseIqFeedback` and answer records; the builder confirms where the answer records live and states it in the PR.
- A1: **Insights** tab exists on a data product for people with `productUpdate`; people without it get 403 from the API and no tab in the UI.
- A2: Top questions list shows grouped questions with counts and trend for the period; counts match the source threads in a test fixture.
- A3: The no-data / low-confidence list shows each question with a reason; a question with an empty result and one with low confidence appear, a normal answered question does not.
- A4: Thumbs-down feedback is listed with its comment and status; thumbs-up items are not in this list. Existing review (`/pulseiq/feedback/{key}/review`) behaviour is unchanged.
- A5: Glossary gaps lists terms from questions that are not in the product's glossary (case-insensitive); terms already in the glossary do not appear; each has a count and an example question.
- A6: **Add to glossary** opens a draft prefilled with the term and example and saves nothing until confirmed. Confirming creates the entry via the existing glossary path, only for people allowed to edit the glossary.
- A7: Privacy: a personal thread not shared with the owner is counted only in aggregate (no user name, no open link, no text beyond the question grouping already shown to owners); a shared thread links through. Test covers both cases.
- A8: Each item's link opens the answer or thread when the viewer may see it; when not, the link is absent and no thread content leaks in the API response.
- A9: Period selector (7 / 30 / 90 days) changes the results; an empty product shows a clear empty state, not an error.
- A10: Insights data is scoped to the viewer's company and the product; a request for another company's product id returns 403/404 and no data.
- A11: Superhero journey (steps 1 to 6 above) recorded with demo data: top question, no-data question, feedback with comment, suggested term, Add to glossary draft.
- A12: Tests for the new service/endpoints pass (backend integration or agent tests, plus frontend tests where the repo has them). Nearby journeys still work: submitting feedback with `POST /pulseiq/feedback`, `GET /pulseiq/feedback`, benchmark list.
- A13: Screen reader and small-screen use: tab, lists and the draft action are keyboard reachable, with text labels (not colour only) for trend and status.

## Metric
Share of data products with an owner opening Insights in the first 30 days; glossary terms added from Insights per product per month; fall in no-data and thumbs-down share of questions for products whose owners used Insights (compared across 30-day periods).

## Out of scope
- Changing how answers are produced or scored; this view only reads what is already recorded. If low-confidence is not recorded today, the builder records a flag with the answer (additive) and notes it; no re-scoring of past answers.
- Showing individual users' names, or reading personal threads that are not shared.
- Auto-adding glossary terms (always a draft the owner confirms).
- Alerts, email digests and cross-product (company-wide) insights.

## Risk
Reads thread and answer data, so access rules matter (A7, A8, A10); the owner should review the privacy tests. Probably touches access checks (reusing `productUpdate`), not changing them. A database migration is required only if answer records live in the SQL database and need a new column; prefer additive Arango fields (as `PulseIqFeedback` uses) to avoid one. If a migration is needed, it needs owner approval.

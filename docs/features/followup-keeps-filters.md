# Follow-up questions keep the filters of the question before

## User need
An analyst asks a product assistant a measured question ("How many flights were cancelled in total?") and then narrows it with a short follow-up ("and by month"). They expect the follow-up to mean the same thing, split by month. Today the follow-up silently drops the filter and answers a different question, and the user may add the wrong chart to a dashboard without noticing. Trustworthy answers must carry forward what the user already asked, and say what was counted.

## Journey
Reproduces the bug, then shows it gone. Test product: a flights product with a `cancelled` flag (Product 295 in the QA tenant); use a `factory-test` dashboard.
1. Open AI Search in Auto mode, scoped to the single product (no Web or Enterprise targets).
2. Ask: "How many flights were cancelled in total?" Expected: 41,016. The SQL has `WHERE cancelled = 1`.
3. Ask: "and by month".
   Before the fix: the SQL is a `GROUP BY month` with no `WHERE cancelled = 1`, about 220K per month. The reading says "Since the question gives no metric, I count all flight records".
   After the fix: the SQL keeps `WHERE cancelled = 1`, monthly counts sum to 41,016, and the reading says it counts cancelled flights by month.
4. Variation, user changes subject: after step 2 ask "and total flights by month". Expected: the cancelled filter is dropped, all flights per month are returned, and the reading says so.
5. Variation, lost session: after step 2 reconnect the AgentHub (page reload, same conversation) and ask "and by month". Expected: the filter is still kept, or the assistant asks which measure is meant. It never answers with all records without saying so.
6. Add the step 3 result to a `factory-test` dashboard and confirm the series is the cancelled series.
Expected at the end: the follow-up answer is the cancelled flights per month, totalling 41,016, with a reading that names the filter.

## Owner ruling (design question)
When a follow-up changes subject (a different measure or entity), the previous filters are dropped. They are kept only for elliptical follow-ups that refine the same question, for example "and by month" or "only for Delta". This is the rule behind A2, A4 and A5.

## Checking it
Every item can be checked on an app copy in a few minutes against the readable warehouse data (BigLake, BigQuery or local Postgres). No benchmark runs.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 "and by month" after the cancelled question returns monthly rows that sum to 41,016.
- A2 The follow-up SQL still contains the `cancelled = 1` predicate.
- A3 The reading text names the carried filter ("cancelled flights by month") and no longer says "the question gives no metric".
- A4 A follow-up that replaces the subject ("and total flights by month") does not carry the old filter.
- A5 A follow-up on a conversation whose previous turn is missing (reconnect) never silently counts all records: it keeps the filter or states the assumption in the reading.
- A6 A self-contained question with no previous turn behaves as before.
- A7 Follow-ups routed to Web or Enterprise still work as before.
- A8 A unit or integration test covers the cancelled then "and by month" case, plus the subject-change case.
- A9 Backend build and the existing Agents and integration tests are not broken; no existing test is edited.
- A10 The app still loads in the recorded journey.

## Metric
Share of elliptical follow-ups (start with "and", "by", "what about", no measure noun) in the single-product route whose SQL keeps the previous turn's WHERE predicates when the user did not replace them. Target: all cases in the QA chain. Secondary: fewer "no metric, I count all records" readings on follow-ups.

## Out of scope
- Redesigning the chat UI or dashboard flow.
- Follow-up handling for Web and Enterprise targets (already rewritten into standalone questions).
- Warning users before adding a series to a dashboard.
- Changes to SQL engine model choice or prompts unrelated to previous-turn context.

## Risk
Over-carrying filters when the user really changes subject ("and total flights by month"). The prompt must say the previous filters are kept unless the new question replaces them, and any deterministic guard fires only for elliptical follow-ups. Paths touched (backend `SearchHub`, `AgentOrchestrator`, SQL answer code): none of auth, access policy, MFA, secrets, settings, migrations, CI, deployment or deletes. No owner approval needed by path.

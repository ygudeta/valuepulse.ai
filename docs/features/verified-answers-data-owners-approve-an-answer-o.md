# Verified answers: data owners approve an answer once and everyone gets it

Ticket A5. Market research: `.factory/intel-A5-market.md` (read; its notes are from search summaries, not full pages). Journeys with screens: `.factory/cuj/cuj.md`.

## User need
A person who manages a data product (permission `productUpdate`) wants the important questions on it to always give the same approved answer, and everyone who asks (permission `productAIChat`) wants to know an answer was approved by a named person and is still current. Today a good answer can be added to the Benchmark, but that only re-tests it; nobody else is served the approved answer.

## Journey
Owner (permission `productUpdate`, demo product **superhero**):
1. In a PulseIQ answer, or on a thumbs-down item in Monitor, or on a Benchmark question, choose **Verify** (next to the existing "Add to benchmark").
2. The **Verify answer** panel opens, prefilled with the question and the SQL the answer used. The owner can edit the question, add alternative phrasings (one per line) and edit the SQL.
3. Choose **Preview**: the SQL runs read-only with the owner's own access and shows the first rows (capped) and the row count. SQL that fails or is not a read-only SELECT cannot be saved.
4. Choose **Save verified answer**. It is stored on the product with approver and date.
5. The product page lists **Verified answers**: question, status (Verified / Needs review), approver, date, use count, with actions Edit, Re-check, Remove.

Asker (permission `productAIChat`):
6. Asks the question in other words (a listed phrasing). PulseIQ runs the verified SQL fresh with the asker's own access and shows the result with a **Verified** badge reading "Verified by <name> on <date>".
7. Asks the same question with an extra filter, another period or another grouping: no badge, normal PulseIQ answer.
8. Asks a near match (high similarity but not a safe match): normal answer plus **Did you mean this verified question?** with the question as one click; choosing it runs the verified answer.

Needs review:
9. When the verified SQL fails, or a table or metric it uses is changed or removed in the product, the entry becomes **Needs review**. It is no longer served with a badge (askers get the normal answer), the owner sees it flagged on the product page, and a notification goes to the owner.

Person without `productUpdate` (user 13): no Verify control anywhere, no Verified answers management list; the API returns 403 for create, edit, remove and preview. They can still see badges on answers.

Expected at the end: a superhero question verified once; asked in other words it shows the badge with approver and date; asked with an extra filter it does not; user 13 sees no Verify control and gets 403.

## How this beats the market
1. **Accountability on the badge**: every Verified badge names the approver and the approval date.
2. **Conservative matching**: a different filter, period or grouping means no badge. Near matches are offered as "Did you mean this verified question?", never silently treated as verified.
3. **Always fresh, always the asker's own access**: the verified SQL runs on every ask as the asker; "verified" never means a cached or over-shared result.
4. **Knows when it is stale**: an answer goes to Needs review when its SQL fails or the tables or metrics it uses change, and stops showing the badge until the owner re-checks it.
5. **From feedback to approval in one flow**: start Verify from an answer, a thumbs-down or a benchmark question, edit phrasings and SQL, preview the result, then see use counts per verified answer on the product page.

## Design notes (for the builder)
- Storage: a new document collection beside `PulseIqFeedback` and `PulseIqBenchmark` (see `Hubs/PulseIqFeedbackService.cs`), additive, no SQL migration. Fields: company, product, question, normalized question, phrasings, SQL, structure fingerprint (filters, period, grouping, metrics, tables), approver id and name, approved at, status, last check, use count, source (answer / feedback / benchmark key).
- Endpoints under `pulseiq/verified` in `PulseIqController`: list, create, update, remove, preview, re-check. Management needs `productUpdate` (same helper as feedback review); listing for the product page also `productUpdate`. Asking is unchanged for `productAIChat`.
- Matching, in order: normalize (case, punctuation, stop words, number words); an exact match on the question or a phrasing is a candidate; the candidate is accepted only if the extracted filters, period and grouping of the asked question equal those of the verified entry. Rewording of the same meaning is allowed through phrasings only (no free fuzzy acceptance). A candidate with high similarity but a differing or unknown part is a near match (suggestion only). Everything else: no match. The rule is pure code with a unit test table.
- Needs review checks run when a product's tables or metrics change, on a failed run, and on Re-check. A failed run caused by the asker lacking access is not a failure of the entry.
- Use count increments only when a verified answer is served.

## Unit test table (match / non-match), question verified: "Which superheroes have the highest strength?" (phrasing "top superheroes by strength")
| Asked | Result |
|---|---|
| Which superheroes have the highest strength? | Verified |
| which superheroes have the highest strength | Verified (case, no mark) |
| Which superheroes have the highest strength?? | Verified |
| top superheroes by strength | Verified (listed phrasing) |
| Top superheroes by strength. | Verified |
| Which superheroes have the highest strength from Marvel? | No badge (extra filter) |
| Which superheroes have the highest strength with blue eyes? | No badge (extra filter) |
| Which superheroes have the highest strength by publisher? | No badge (different grouping) |
| Which superheroes had the highest strength last year? | No badge (period added) |
| Which superheroes have the lowest strength? | No badge (opposite meaning) |
| Which superheroes have the highest speed? | No badge (different metric) |
| Which villains have the highest strength? | No badge (different entity) |
| Show the strongest superheroes | Did you mean (near, not a listed phrasing) |
| Who are the strongest superheroes in the data? | Did you mean (near) |
| What is the weather today? | No badge, no suggestion |
| (empty text) | No badge, no suggestion |

## Acceptance criteria
Mirrors `.factory/acceptance.json`; every item can be shown on the local slot with demo data (owner, `--session`, `--as 13`).

## Metric
Share of questions answered from verified answers on products that have them; thumbs-down rate on verified answers vs other answers; share of verified answers in Needs review older than 14 days (should stay low); number of products with at least one verified answer in 30 days.

## Out of scope
- Verifying across products (an entry belongs to one product).
- Auto-verification (a person always approves; benchmark and feedback only prefill).
- Changing how normal answers are produced, or the Benchmark itself.
- Parameterised verified queries (one fixed question per entry).

## Risk
Touches an access check only by reusing `productUpdate` and `productAIChat` and adds new endpoints (needs owner attention on the 403 tests, A8). It runs SQL typed by a person, so SQL must be read-only and run with the caller's own access (A5, A6). No SQL database migration is planned (document store only); if one proves necessary it must be additive and goes through `tools/migration-check.py`.

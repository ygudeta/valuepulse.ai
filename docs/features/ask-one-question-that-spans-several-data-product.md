# Ask one question that spans several data products through shared business objects

Ticket A48 · area: data platform / ontology · PulseIQ

## User need
A manager asks across departments ("revenue for customers with open complaints"). The two halves live in different data products, often on different connections. Today they must ask twice and join by hand. An owner needs to say once "these two entities are the same business object, matched on this key", see how well they match before it goes live, and then let PulseIQ answer one question across both, under each asker's own access.

## Terms
- **Shared object**: a link, owned by a person, that says entity X in product A and entity Y in product B are the same business object, matched on a chosen key column on each side. Two to three products per link; more is out of scope.
- **Match preview**: before saving, the match rate and a sample of unmatched keys on each side.
- **Combined answer**: each product is queried on its own, aggregated to the key and bounded, then joined on the key in memory.

## Journey
1. The owner opens a product's Ontology (`/products/<id>` Ontology tab) and chooses "Link to another product's entity" on an entity.
2. They pick the second product and entity (only products they can use are listed), then pick the key column on each side.
3. "Preview match" shows: rows per side, distinct keys per side, match rate, duplicate-key warning (one-to-many), and up to 10 unmatched example keys per side. The key pair cannot be saved until a preview has run on the chosen pair.
4. They name the object and save. The link shows its last preview numbers, owner and date.
5. A manager opens PulseIQ and asks a question that needs both products (e.g. "revenue for customers with open complaints").
6. PulseIQ queries each product under the asker's access, aggregates each side to the key, joins, and answers. The result table labels each column with the product that supplied it, and shows "N rows matched, X unmatched in <product A>, Y unmatched in <product B>".
7. If a limit cut a side short, the answer says so ("Complaints: first 5,000 keys only").
8. A person without access to one product asks the same question and gets a plain refusal naming the product, with no numbers from the other product.

Expected at the end: one answer, every column tagged with its product, unmatched counts visible, totals equal to the hand-computed numbers.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. Test setup: two local products, one on Postgres and one on MySQL, with `factory-test` customer keys. Users: owner; `--as 13` (Bea) lacking the second product; `--as 15` with both.

## How this beats the market
1. **Preview before it goes live.** Owners see match rate and unmatched examples before a link can be saved, and the numbers stay on the link.
2. **Every column says where it came from.** Each answer column names its product, and unmatched counts per side sit next to the result, so a clean join is told apart from a lossy one.
3. **Your access, not the link's.** Each product is queried as the asker. A missing product gives a plain refusal naming it, never a partial answer.
4. **No double counting by design.** Each side is aggregated to the key before joining, so one-to-many links cannot multiply totals; tested against hand queries.
5. **Bounded, honest limits.** Across connections only aggregated, bounded results are combined (no raw table copies), and the answer says when a limit truncated a side.
6. **Business owners set it up**, in the product screen, without writing join code.

## Metric
- Share of cross-product questions answered with all columns labelled and counts shown (target 100%).
- Number of saved links whose preview ran before save (target 100%).
- Refusals for missing access versus answers with partial data (partial must stay at 0).
- Hand-query comparison on the test products: total difference 0.

## Out of scope
Automatic entity matching; more than three products in one question; writing across products; copying raw tables between connections; changing how single-product questions work.

## Risk
- **Additive migration**: new table(s) for shared-object links (new tables only, no change to existing tables). Qualifies for the Atlas additive-migration path (`tools/migration-check.py`).
- **Cross-source access checks**: security review applies. Per-product access is checked for the asker at query time, not at link time; the link never grants access. Link management is limited to owners of both entities' products.
- No secrets, settings, CI or deletes of data.

# Object explorer: search, filter, save and act on business objects (A15)

## User need
An operations analyst works with customers, flights and orders, not tables. Today the product's Data tab only drills through links and exports. They need to find a group of objects ("customers with more than 3 late orders"), understand it at a glance, keep it under a name, share it with colleagues, and act on it through the same approval and audit path that single actions already use.

## Journey
Full steps with screen grabs: `.factory/cuj/cuj.md` (user flow: `.factory/diagrams/user-flow.png`).
1. Open a data product with a certified ontology, then its ontology Data tab. A new **Explore** view lists the object types the viewer may see.
2. Pick an object type (e.g. Customer). The table loads page 1 from the server with a total count.
3. Type a name in the search box and press Enter: the table, counts and charts narrow to matches.
4. **Add filter**: choose a visible property (text, number, date, yes/no) and a condition. Hidden or masked properties are not in the list.
5. **Add filter on linked objects**: choose a link (e.g. Customer → Orders), optionally a condition on the linked object ("status is Late"), and a rule ("has any", "has none", "count is more than 3"). The dialog shows "N customers match" before it is applied.
6. Each visible property has a small panel: distinct-value counts as a bar list for text and yes/no, a histogram for numbers and dates. Choosing a bar adds that value as a filter (keyboard: Enter on the bar; the same data is available as a table via "Show as table").
7. Open an object (title link): the object page shows properties, linked objects (with counts and links), available actions, and action history (who or which agent ran what, status, approver, time).
8. **Save set**: name it, choose "live filter" (re-runs each time) or "snapshot" (fixed object list), and share with people who can read the product. Reopen from "Saved sets".
9. Tick rows (or "all matching", capped), choose **Run action**, pick an existing ontology action. The run goes into the existing approval flow; the approver sees the exact objects; the run appears in each object's action history and in the audit log.
10. Restricted viewer (user 13): the same screens show no restricted attribute anywhere: not in columns, filter list, counts, charts, object page or the API.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (22 items, each checked on app slot 2 with the certified ontology, owner and `--as 13`, factory-test data).

## How this beats the market
1. **Filter on linked-object aggregates**: "customers with more than 3 late orders" in plain steps, with the match count shown before applying.
2. **Hidden stays hidden everywhere, proven**: filter pickers, counts, chart buckets, search and the object page are computed only from fields the viewer may see; an automated test as a restricted user covers page, API and facet counts.
3. **Live filter or frozen snapshot, clearly labelled**, shared so recipients see only the rows and fields their own access allows (sharing never widens data access).
4. **Bulk action through approval and audit**: the approver sees the exact rows and a before/after summary; the run is recorded in every affected object's action history.
5. **Usable by everyone, tested at scale**: documented keyboard and screen-reader operation of the table, filters and charts (every chart has a table alternative), and a tested 100k-row object type with server-side paging.
(Considered for a later ticket: an AI agent taking a saved set as input and only proposing actions for approval. Here we only make sure agent-originated runs, which already exist, show in the same history.)

## Metric
Share of object-type sessions where an analyst saves a set or runs an action within the session; median time from opening the explorer to a saved set; share of bulk runs approved without being sent back for "wrong rows". Counted from audit events, no personal data.

## Out of scope
Maps; editing values outside actions; cross-product search; agents taking a saved set as input; changing the ontology or the existing action definitions; running an action on more than 1,000 objects in one go (the UI says so and asks to narrow the set).

## Design decisions (rulings, owner can change)
- Ruling: bulk run cap 1,000 objects, as the closest product does · protects the approval path from huge runs · cost if wrong: the cap is a constant, easy to raise.
- Ruling: a saved set stores filters (live) or object keys (snapshot), never row values · avoids copying masked data · cost if wrong: snapshots of keys can go stale, labelled in the UI.
- Ruling: "count over a link" supports has any / has none / count `>`, `>=`, `=`, `<` N, optionally with a condition on one linked property · covers the stated example without a query language.
- Hidden check: each property is checked against the viewer's ontology visibility and masking at request time on the server. A hidden property in a request is rejected with 400, never ignored. A filter, facet or chart on a property that only becomes hidden later makes a saved set show "this filter uses a field you cannot see" and drop the filter for that viewer, without revealing the field's name or values.
- Counts: facet counts for masked-but-visible attributes (partly masked) are not offered; only fully visible properties get facets.

## Risk
- **Migration (additive)**: new tables for saved sets and their shares; no change to existing tables. Qualifies for `tools/migration-check.py` (new tables, indexes and foreign keys only).
- **Extends masked read paths**: security review applies (visibility checks on search, filter, facets, charts, object page, saved-set replay).
- **Sharing**: grants read of a saved set only to people who already can read the product.
- Uses the existing action run, approval and audit path unchanged; no change to auth, settings, CI or deployment.

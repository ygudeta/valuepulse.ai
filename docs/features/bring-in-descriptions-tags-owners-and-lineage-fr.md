# Bring in descriptions, tags, owners and lineage from warehouse catalogs

## User need
A data steward with Unity Catalog (Databricks), Snowflake or BigQuery connected wants what the warehouse already knows (descriptions, tags or labels, owners, who has access at the source) to appear in ValuePulse catalog pages without retyping, without losing anyone's edits, and with clear notice of what could not be read.

## Journey
Flow diagram and screens: `.factory/cuj/cuj.md`.
1. Steward opens a connected source and chooses **Sync catalog details**.
2. ValuePulse reads, per platform and only what the connection may read:
   - Databricks: information_schema comments, tags and privileges. Lineage already read stays as is.
   - Snowflake: comments, tag references and grants. Editions without tags are handled: tags are skipped with the reason, the rest syncs.
   - BigQuery: labels, descriptions and Dataplex aspects where Dataplex is enabled.
3. A run summary shows added, updated, unchanged, kept-your-edit and skipped counts. Each skipped item names the missing privilege or edition and how to fix it.
4. On catalog pages, imported descriptions, tags/labels and owners are marked **From source** (platform, sync time). Tags are filterable.
5. If a person has edited a description, their value stays. The source value is shown beside it with **Accept source value**; accepting replaces the human value (the earlier value stays in history).
6. A read-only **Source access** panel lists source grants, labelled informational.
7. The steward sets a schedule (e.g. daily); later runs update changes only and create no duplicates.
Expected at the end: catalog pages are enriched, marked by origin, and nothing human-written is lost.

## How this beats the market
1. Source value and the person's edit side by side with one Accept; a sync never silently overwrites a human.
2. Every imported description, tag, label and owner is marked "From source" with platform and sync time; tags filterable.
3. A plain run summary per sync naming each item skipped for lack of privilege or edition and the fix.
4. Source grants as a read-only "Source access" panel that never changes ValuePulse access.
5. PulseIQ reads the synced details and cites them as "From source".
(Scout notes: .factory/intel-A30-market.md, local only.)

## Rules
- Reading only. Nothing is written back to the source.
- Source grants and owners are information. They never create, change or remove ValuePulse permissions, roles or sharing.
- Credentials stay in the existing connection store; no secret or personal data in logs or the summary (owner shown by name or email as the source gives it, visible only to those who can see the asset).
- Re-running the sync is idempotent: same source state gives zero changes.
- A failure on one item or platform does not stop the others; it appears in the summary as skipped or failed.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. Proof on a local slot uses `factory-test` objects with comments and tags created on each platform (when credentials exist; otherwise recorded fakes at the connector boundary, stated plainly). Databricks may answer 403 while the owner is away: that is an environment problem, so Databricks items are proven by tests against the extractor and, where a live source is unavailable, marked untested, not passed.

## Metric
Share of catalog assets in synced sources that have a description, an owner and at least one tag (up); stewards' manual description edits for synced sources (down); sync runs with unexplained skips (zero).

## Out of scope
Writing tags, descriptions or owners back to sources; catalogs from other cloud providers; using source grants to grant or limit ValuePulse access; automatic merging of conflicting text.

## Risk
Reads source grants; must not touch access policy or secrets. Storing synced details probably needs new tables or fields: a migration that only adds new tables can be approved by Atlas's check (`tools/migration-check.py`); a change to an existing table needs the owner (rule 7). Engineering should store source values apart from human values (so no existing field changes) and avoid touching auth or sharing code.

# Dashboards: drill down through levels and see the records behind a number

## User need
A viewer investigating a number on a board (for example "revenue is down in the West") needs to go from the summary to the cause: down through levels (region, then city, then store) and then to the actual rows behind any mark or KPI. Today only the date level of a time chart can be drilled, and nobody can ask "what is behind this KPI?". The viewer must be able to trust what they see: the rows add up to the number on the tile, and they see only what the widget itself is allowed to show them.

## Journey
1. Open a board built on a local BIRD product (e.g. Formula 1 board `/bi/2868822`) as the owner, on a bar or column chart whose category has levels (hierarchy from the semantic model, for example Country, then City, then Store; or levels the user picks).
2. On the chart, open the widget menu and choose **Drill down**. If the semantic model defines a hierarchy for the chart's category, the levels come from it. Otherwise the user picks the next level from a list of the model's dimensions. A **breadcrumb** appears above the chart: `All > Region: West`.
3. Click a mark (e.g. West). The chart now shows the next level (cities in the West); the breadcrumb reads `All > West`. Click a city: it shows stores in that city; breadcrumb `All > West > Springfield`. At the last level, the mark offers only **See records**.
4. Click a breadcrumb item (`All` or `West`) to go back up. The chart returns to that level. Back and forth works without reloading the board.
5. On any mark, or on a KPI tile, choose **See records**. A panel opens with the underlying rows for that filter: paged (default 50 per page), sortable by clicking a column header. At the top: `Records: 1,248 = tile 1,248` (reconciled), or a visible mismatch warning with the two numbers if they differ.
6. If the result is bigger than the row cap, the panel says `Showing first 10,000 of 48,213 rows` and says so again in the exported file.
7. Choose **Export CSV** or **Export XLSX** in the panel. The file holds the same rows, in the same order, with the same masked values, and a first-line or sheet note when capped.
8. Choose **Open as SQL in Explorer**. Explorer opens with the exact SQL the server built, ready to run, under the viewer's own permissions.
9. On any widget menu, choose **Export data**: downloads the widget's own data as CSV or XLSX (no drill filter), same access checks and masking.
10. Repeat as another person (`--as 13`, a business user). Columns that are masked for them show as masked, with a one-line reason; data they are refused is refused (a clear message), never silently dropped and never shown.
Expected at the end: the viewer has gone two levels down, seen the rows behind a mark, confirmed they add up to the tile, and taken them to a file or to SQL.

## Design (what the build must follow)
- **Server side, from the widget's own query.** The client sends only the widget id, the drill path (level and value pairs, or the clicked mark's filter), page, sort and format. The server loads the saved widget, rebuilds the query from the widget's own query and sources, adds the filter and the new level, and runs it through the same access checks and masking that the widget's own run uses. The client never sends SQL, and a client-sent column name is validated against the widget's source columns.
- **Reuse, do not change, access checks.** No change to access policy or masking code; the new endpoints call the same code path as the widget run.
- **Hierarchy.** Taken from the semantic model when it defines one; otherwise chosen by the user from the model's dimensions. The user's choice is saved with the widget display settings (not the data).
- **Row cap.** One fixed cap of 10,000 rows (builder may change it with a Ruling), stated in the panel and in exports.
- **Reconciliation.** The record count or sum for the filter is computed by the server on the same filter and compared with the tile's value; the panel shows both.
- **Shareable.** The drilled state is in the URL (board, widget, path), so a colleague or an AI agent who opens the link sees the same view under their own permissions.

## How this beats the market
1. **Proof that the rows match the number.** Every "See records" view shows `Records 1,248 = tile 1,248`, with a visible warning if they differ. No product we looked at shows this.
2. **Honest row cap.** "Showing first N of M rows" in the panel and in the exported file, so nobody mistakes a capped download for the whole data.
3. **Same access and masking by construction.** Queries are rebuilt on the server from the widget's own query; masked columns show as masked with a reason, and refused data is refused in drill, records and export alike.
4. **Breadcrumbs and a shareable link.** Region > City > Store with a way back at every step, and a link that a colleague or an AI agent can open under their own permissions.
5. **Records open as SQL in Explorer.** The exact server-built query is one click away, so an investigation continues in Explorer instead of ending in a dead-end table.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1 to A14). All items are provable on a local app slot with the owner, `--session`, and `--as 13`, on a local BIRD board.

## Metric
Share of boards where a viewer uses Drill down or See records at least once in the first week; share of "See records" views that show "reconciled"; fewer follow-up questions in chat of the type "what is behind this number" (answer-quality tracking). A "mismatch" shown to a user is treated as a defect and counted.

## Out of scope
- Drill to another board (page actions already exist).
- Editing records.
- Changing access policy, masking rules or the semantic model's hierarchy editor (hierarchies are read; picking levels uses existing dimensions).
- Row-level data for products whose connection is down (Databricks catalogs): use local BIRD products.

## Risk
None expected: reuses access checks and must not change them. Touches BI widget UI and a new read-only endpoint set. If the builder finds that the access checks cannot be reused without changing them, stop and write a Ruling (security-sensitive).
Dependency: the cross-filter ticket (a click on a mark filters other widgets; drill state must show in the same filter indicator and not conflict).

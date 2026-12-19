# Wiki pages with live data blocks: KPI tiles, charts and tables that stay current

Ticket A14. CUJs and screen grabs: `.factory/cuj/cuj.md`. Market notes: `.factory/intel-A14-market.md`.

## User need
An analyst writing a team wiki page wants numbers on the page that stay current and come from governed data products, not pasted screenshots. Readers want to trust the number: when it was computed, whether the source is certified, and to open it in Explorer. Readers must only ever see data they are allowed to see.

## Journey
1. Open WorkIQ > Wiki, open a page, click into the editor.
2. Insert > Data block.
3. Pick a source: a data product KPI, a saved query or a table (search box).
4. Choose how to show it: KPI tile, chart or compact table.
5. A preview runs as the analyst. Click Insert.
6. Save and reload: the block is on the page and shows the current result.
7. A reader opens the page. Each block shows the result with an "as of" time, a certification badge, Refresh and Open in Explorer.
8. A reader with no access to the source sees a plain notice and no numbers.
Expected at the end: the page shows live, access-checked data, and the source is listed in the page's lineage.

## Behaviour rules
- **Reference, not data.** The saved page holds only the source reference and display type (plus title). No rows, no values, no cached result.
- **Runs as the viewer.** Every load and Refresh runs with the viewer's own access using the existing query access guards. No grant: the API returns a "no access" result with no rows, and the block shows a plain notice. Never another person's cached rows.
- **Row cap.** Results are capped (compact table shows the cap and says "first N rows" when cut). KPI uses the first value; chart is capped to a sensible number of points.
- **States.** Loading (skeleton), error (message and Try again), source deleted (clear message), no access (notice).
- **Footer on every block.** "as of" time, certification badge (from the source), Refresh, Open in Explorer.
- **Chart text alternative.** Each chart has an accessible text summary (type, number of points, highest and lowest) and the compact table view is available.
- **Lineage.** On page save the existing wiki link sync records the data source as a source of the page, so Usage/lineage shows which pages depend on it.
- **Version history.** Page versions keep the block reference; an old version shows the block (running as the viewer now).
- **Reuse** the existing chart/KPI components and the existing query access guards. Light and dark themes.

## How this beats the market
1. Every block runs as the reader. Without a grant it shows a plain notice and the API sends no rows; there is no cached copy to leak.
2. Freshness, trust and access in one footer: "as of" time, certification badge, Refresh and Open in Explorer on every block.
3. Blocks store a reference only, and the existing link sync records page-to-source lineage, so owners can see which pages use a data product.
4. Every chart ships with a generated text alternative and a compact table view, in light and dark.
5. Deleted or decertified sources show a clear state on the page, and version history keeps the blocks.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1 to A14). Seen on a local slot with BIRD sample data: owner inserts each block type and reloads; `--as 13` (no grant) sees the notice. Integration test covers the no-grant API response.

## Metric
Share of wiki pages edited in the last 30 days that contain at least one data block; share of data products referenced by a wiki page (from lineage).

## Out of scope
WorkIQ file editors (documents, sheets), block parameters, scheduled snapshots, AI insertion of blocks.

## Risk
None expected: reuses existing access guards, no new permissions, no Program.cs change. No migration is expected (block reference lives in the page HTML/content). If a migration turns out to be needed it must be additive only.

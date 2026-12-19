# Wiki organisation: space home, own templates, move and copy, export

## User need
A space owner of a growing wiki wants to keep it findable: see at a glance what is pinned, what changed, what is due for review and which drafts are theirs; reuse a good page as a template; reorganise pages (with their children) across spaces without breaking links or leaking content to the wrong audience; take a page or a section out as a PDF or Markdown zip; and find text inside one space with the match highlighted.

Today a space opens straight to its tree. Pages can only be reordered or re-parented inside one space (`PUT wiki/pages/{id}/move`), there is no copy, no template of your own, no export, and search is not scoped to a space. Market notes: `.factory/intel-A44-market.md`. CUJs with screens: `.factory/cuj/cuj.md`.

## How this beats the market
1. **Audience preview before move or copy.** Before anything changes, ValuePulse lists who gains and who loses access (by group and count) and asks for confirmation when the audience changes. Rights are checked on both spaces.
2. **Keyboard-first tree.** Every tree action (move, copy, reorder, save as template) works by keyboard and from a "Move to..." menu twin of drag; results are announced to screen readers.
3. **One space home** with Pinned, Recently updated, Due for review and My drafts, with no macros to build.
4. **Permission-safe export** of a page or whole subtree as PDF or Markdown zip: only what the exporter can read, data blocks frozen as a dated snapshot of the exporter's own result, and a manifest naming what was left out.
5. **Copies start clean:** no comments, not verified, so a copy never looks trusted when nobody checked it. Links and backlinks follow a move.
6. **Agents are bounded by the person.** When an AI agent moves, copies or exports on someone's behalf, it uses that person's rights, shows the same preview, and the action is logged under the person and the agent.

## Design
- **Space home** (`GET wiki/spaces/{id}/home`): sections Pinned (owner-chosen, max 10), Recently updated (10), Due for review (pages whose `ReviewBy` is in the past or within 14 days), My drafts (the caller's autosaved drafts and unpublished pages in this space). Each section lists only pages the caller can read. Empty sections show a short hint, not a blank. Home is the default landing of a space; the tree stays at the side.
- **Pins:** owner and editor can pin or unpin a page from its menu. New table `WikiPagePins` (space, page, order, pinned by).
- **Own templates:** "Save as template" (page menu) stores title, structure and content of the page, minus comments, verification, attachments and data-block results (data-block settings are kept, results are not). Space owner and editor only. New table `WikiSpaceTemplates` (space, name, description, html, created by). Space templates appear first in "New page > From template", with a Delete for owner. Existing built-in templates are unchanged.
- **Move** (page and children, to another space or another parent): caller needs edit rights on the source space and on the target space. The server returns a **preview** (`POST wiki/pages/{id}/move-preview`): page count, who gains access, who loses access (by group and person count), pages with data blocks whose source the audience cannot read, and links that stay valid. If the audience changes the UI shows the preview and requires an explicit "Move anyway". Link and backlink records point at the page id, so they survive; the page keeps its id, versions, comments, verification and followers. Moving a page under its own child is refused.
- **Copy** (page, optionally with children): same rights check and preview. A copy gets new ids, the caller as owner, **no comments, not verified, no followers, no history** (version 1), title with "(copy)" when the target already has the title. Data-block settings are kept.
- **Export** (`GET wiki/pages/{id}/export?format=pdf|md&subtree=true|false`): includes only pages the caller can read; skipped pages are listed in a manifest (`MANIFEST.txt` in the zip, a last page in the PDF). Data blocks are written as a table of the **exporter's own result** with a "Snapshot taken <UTC date and time>" caption; if the exporter cannot run the block it is replaced by "Data not available to you". Comments and suggestions are not exported. Markdown zip: one `.md` per page in folders following the tree. Capped at 200 pages per export, with a clear message above that.
- **Search in space** (`GET wiki/spaces/{id}/search?q=`): reuses the existing wiki text search, filtered to one space and to pages the caller can read, returns title plus a snippet with the matches marked (`<mark>`, text escaped). Home has the search box.
- **Tree accessibility:** the tree follows the tree-view pattern (arrow keys move focus, Right/Left expand and collapse, Enter opens). With a page focused, `Alt+Shift+Up/Down` reorders, `M` opens "Move to...", `C` opens "Copy to...". The same actions are in each row's "..." menu. Drag stays as a mouse shortcut. Every result is announced in a polite live region ("Moved 3 pages to Finance").
- **Agents:** the existing agent wiki tools gain move, copy and export through the same service methods with the requesting person's identity, and write an agent audit entry (existing `AgentAudit`).
- **Data:** new tables only (additive migration): `WikiPagePins`, `WikiSpaceTemplates`. A cross-space move updates `SpaceId` on existing pages (data update, no schema change). No drops, renames or raw SQL.
- **Data minimisation:** the preview shows counts and group names, not lists of personal details beyond what the space member screen already shows to owners.

## Journey
1. As the space owner open the factory-test space "factory-test Handbook": the home shows Pinned, Recently updated, Due for review, My drafts.
2. Pin a page. Type a word in the home search: results show a highlighted snippet.
3. Open a page's menu, Save as template; open New page > From template and see it first.
4. Focus a page with children in the tree, press `M`, choose the restricted space "factory-test Finance". The preview says the audience changes (viewers lose, Finance members gain); confirm. The page and children appear in Finance; an old link to the page still opens it; its backlinks are intact.
5. Copy the page back to Handbook with children: the copy has no comments and is not verified.
6. Export the page with subtree as PDF and as Markdown zip: a data block shows a dated snapshot.
7. As Bea (`--as 13`, viewer of Handbook, not in Finance): Move and Copy are not offered; calling the API returns 403; export omits pages she cannot read and lists them in the manifest.
Expected at the end: both spaces hold the right pages, nothing leaked, exports match the reader's rights.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1 to A18).

## Metric
Share of spaces with at least one pin in 30 days; share of moves where the preview was shown and confirmed versus cancelled; pages opened from Due for review per week; exports per week. Zero cases of an export or copy containing content the person could not read (tests prove it).

## Out of scope
Public publishing or share links; per-page permissions; whole-space export; PDF export of Markdown zip contents; moving between companies; Office-format export; changing the existing verification or comment features; real-time tree updates for other viewers.

## Risk
Database migration (additive: two new tables, indexes on them only), checked by `tools/migration-check.py` and approvable by Atlas if it passes. Move, copy and export enforce access rights, so the access-check code is reused (existing wiki space role check) and not changed; no change to auth, access policy, secrets, settings, CI or `Program.cs`. Cross-space move updates existing rows (no deletes).

## Dependencies
Builds on wiki comments, verification, suggestions and live data blocks (all merged). Snapshot export of data blocks works with the data-blocks feature; if a block cannot run for the exporter it falls back to "Data not available to you".

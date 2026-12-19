# Wiki: suggestions and version comparison

## User need
A reader who spots an error in a wiki page wants to propose a fix without being able to change the page. The page editor wants to review each proposed change in context and accept or reject it. Anyone reviewing history wants to see exactly what changed between two versions.

Today wiki pages only offer "restore a whole version" (`WikiService` versions, History panel). Documents already have suggesting mode; wiki pages do not. Market notes: `.factory/intel-A37-market.md`. CUJs with screens: `.factory/cuj/cuj.md`.

## How this beats the market
1. Every inserted or removed span carries colour, underline or strikethrough **and** hidden screen-reader text ("inserted: ...", "deleted: ..."), so the diff does not rely on colour alone.
2. A suggestion made on an older version is applied only where its original text still matches exactly once; otherwise it is flagged "Needs review" with the reason and never overwrites newer work.
3. Accepting on a Verified page asks whether the page stays verified or goes back for re-check, tying suggestions to trust status.
4. Every accepted suggestion creates a version that names both the suggester and the accepting editor.
5. Compare works on any two history versions, shows a change count first, and diffs headings, lists, tables and data blocks as units.
6. A suggestion from an AI agent is labelled AI-drafted and, like any suggestion, takes effect only when a human editor accepts it.

## Design
- **Suggest edit:** a person with the viewer role (or any role that cannot edit) sees "Suggest edit" instead of Edit. They edit a private copy in the normal editor and Send with an optional note. Nothing changes on the page. Editors and owners may also suggest.
- **Suggestion record:** page, suggester, base version, proposed HTML, note, status (open, accepted, rejected, needs review), decided by and when, resulting version. Stored in **new tables only** (additive migration): `WikiSuggestions` and `WikiSuggestionChanges` (one row per change: index, kind, original text, proposed text, status). No existing table changes.
- **Diff engine (pure function, no database):** compares two HTML documents block by block (heading, paragraph, list item, table cell, data block), then word by word inside a changed text block. Data blocks (the existing live data blocks) are compared as one unit by their settings. Output: ordered changes, each with kind (added, removed, changed), and counts.
- **Apply engine (pure function):** applies one change to the current page HTML. If the suggestion base equals the current version it applies. If the base is older, a change applies only when its original text appears exactly once in the current block; zero or multiple matches mark that change "needs review". Applying never removes text it did not match.
- **Review:** the toolbar shows the count of open suggestions for editors and owners only. The review screen shows the highlighted diff with Accept and Reject per change. A suggestion is closed when all its changes are decided.
- **Accept:** only owner and editor roles (the existing `canEdit` rule). Creates a new page version with a history line "Suggested by X, accepted by Y". Reject keeps the page unchanged.
- **Verified pages:** when the page is Verified, Accept asks "Keep verified" or "Send back for re-check"; the choice is recorded. Cancel leaves everything as it was.
- **Notifications:** the suggester is told when each suggestion is decided; the page author and followers are told when a suggestion arrives and when it is accepted (existing wiki notification centre).
- **Compare:** in Version history, tick any two versions and choose Compare. Shows the diff with a change count, unchanged sections collapsed, next and previous change buttons. Readable by anyone who can read the page's history today.
- **Accessibility:** colour is never the only signal; every change has screen-reader text; Accept, Reject and next/previous are reachable by keyboard; counts are announced politely.
- **Data minimisation:** a suggestion is visible only to its suggester and to editors and owners of the space.

## Journey
1. As Bea (`--as 13`, space viewer) open a factory-test wiki page: Edit is absent, Suggest edit is present. Change a sentence, add a note, Send.
2. As the owner open the page: the toolbar shows 1 open suggestion; open it, see the highlighted diff.
3. Accept one change; the page gets a new version naming Bea. Reject another; the page keeps its text.
4. Open History, tick two versions, Compare: the diff and count appear.
Expected at the end: the page holds only accepted changes, history names the suggester, Bea has a notification for each decision.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1 to A14).

## Metric
Share of suggestions decided within 7 days; share of accepted suggestions that applied without a "needs review" flag; compare opens per week. Zero cases of a suggestion overwriting newer text (unit tests prove it).

## Out of scope
Live suggestion cursors and real-time co-editing; WorkIQ file editors; changing how autosaved drafts or comments work; per-character change history; auto-accepting suggestions.

## Risk
Database migration (additive: new tables only), checked by `tools/migration-check.py`; approved by Atlas if it passes. Touches access rules only by reusing the existing wiki edit role check (no change to access policy). No secrets, settings, CI or `Program.cs` changes.

## Dependencies
Needs wiki autosaved drafts (merged) and wiki comments (merged); builds on both.

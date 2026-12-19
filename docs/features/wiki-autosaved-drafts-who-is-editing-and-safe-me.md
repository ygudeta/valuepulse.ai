# Wiki: autosaved drafts, who is editing, safe merge of simultaneous edits

## User need
People who edit the same wiki page should never lose typed work. Each editor works in a private draft that saves itself; they can see who else is editing; and when they publish after someone else, their changes merge with the newer page instead of being refused.

Today a second saver gets "The page changed" (409, `WikiService.SavePageAsync` with `expectedVersion`) and their work is at risk.

## How this beats the market
1. Every editor (person or AI agent) has a private autosaved draft with a visible Saved state, so one person's Discard cannot touch another's work.
2. Publish merges by block; a block is never silently dropped, and unit tests prove it.
3. Overlapping blocks are shown side by side with Keep mine, Keep theirs and Keep both, fully keyboard operable.
4. "Is editing" disappears within seconds of a tab closing, so it can be trusted.
5. An AI agent's page change arrives as a draft labelled with the agent's name and goes through the same conflict screen, so people review it like a colleague's edit. (Where agent edits already exist they keep working as today; routing them through drafts is a follow-up if it needs changes outside this ticket.)

## Design
- A page's content is HTML. A **block** is a top-level element of the sanitized HTML (paragraph, heading, list, table, ...), identified by its position in a three-way comparison of **base** (the page version the draft started from), **mine** (draft) and **theirs** (current published).
- Merge (pure function, no database): blocks changed only by me or only by them are taken; blocks changed identically are taken once; a block changed by both differently is a **conflict**, never auto-resolved. A block deleted by one side and edited by the other is a conflict. Insertions are kept in order. The result contains every block that either side added or kept.
- New tables only (additive migration): `WikiPageDrafts` (page, user, base version, title, html, updated) with one draft per page per user, and `WikiPageEditors` (page, user, last seen) for presence. No existing table changes.
- Presence: the open editor sends a heartbeat every ~10 s through short polling of a new endpoint (or an already registered hub); an editor not seen for 30 s is not listed. No `Program.cs` change.
- Autosave: debounced, every ~3 s after typing stops, to the draft endpoint; the toolbar shows Saving / Saved / Not saved (retrying).
- Readers (`GetPageAsync`, search, tree) read only the published page. Drafts are visible only to their owner.
- Publish: if the page version equals the draft's base, publish as today (new version). Otherwise merge; no conflicts: publish merged and say so; conflicts: open the conflict screen, publish only after every conflict is resolved. Publish deletes the draft. Discard deletes only the caller's own draft.
- Leaving with unsaved text (not yet autosaved) raises the browser's leave warning; once Saved, leaving is silent.
- Permissions follow the existing wiki edit rules; a person who cannot edit the page cannot create a draft.

## Journey
1. As owner open a factory-test wiki page, press Edit, type; the bar shows Saved.
2. Reload mid-edit: the draft returns.
3. As Ana (--as 15) open the same page in Edit: banner says the owner is editing; the owner sees Ana.
4. Publish in both orders, once with different blocks, once with the same block, and resolve the conflict by keyboard.
Expected at the end: published page holds all the work; readers saw only published text throughout.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1 to A14).

## Metric
Share of publishes that finish without a "page changed" refusal (target 100%); count of drafts restored after reload; zero lost blocks in merge tests.

## Out of scope
Character-level real-time co-editing; WorkIQ file editors; changing how existing agent writes work.

## Risk
Database migration (additive: new tables only), checked by `tools/migration-check.py`. No auth, secrets, settings or CI changes. No `Program.cs` change.

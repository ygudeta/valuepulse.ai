# Turn meeting action items and chat messages into Work items

Ticket A18. Critical user journeys, screens and flow diagram: `.factory/cuj/cuj.md`. Market notes: `.factory/intel-A18-market.md` (local only).

## User need
A meeting host or chat participant needs follow-ups to become real Work items with an owner and a date, without retyping them and without losing where they came from. Today an action item in a recording's notes, or a request in a chat, is only text and gets lost.

## How this beats the market
1. **One reviewable table, nothing created by surprise.** All of a recording's action items appear in one table (title, project, assignee, due date). A row we are unsure about arrives unchecked. Nothing is created until the user confirms.
2. **No duplicates.** An action item or message that already produced an item shows that item's key and cannot produce a second one.
3. **The exact moment, only for those who may see it.** The item stores the recording time or the message as its source. The link is shown on the item only to people who may open that source; for everyone else it is absent.
4. **People and AI agents in one match.** The owner name is matched against people and AI agents together. A name that matches nobody, or more than one, stays unassigned. We never guess.
5. **Type a key, see the item, with no set-up.** A key such as AIF-12 typed in any chat becomes a preview checked against the reader's own Work permission. Without access it stays plain text. There is no per-channel connection step.

## Design
Uses the existing Work service (`WorkTrackerService`) and its permissions: `work:read` to see, `work:write` to create. AI agents obey the existing agent rules. New tables only; no existing table changes. Every rule is enforced on the server.

**Journey A: recording action items.** On a recording's Summary tab, the Action items section gets a "Create items" button (shown to people with `work:write` who can open the recording). It opens a review table with one row per action item that has no item yet:
- Checkbox, Title (the action item text, editable), Project (a picker; the project the user last used is preselected), Assignee (matched from the owner name), Due date (read from the due text when it is a clear date; otherwise empty), and the moment in the recording (mm:ss).
- Assignee matching: the owner name is compared with people and AI agents of the company, ignoring case and accents. Exactly one match: assigned. No owner text: unassigned, row stays checked. Owner text with no match or several matches: unassigned, the row is **unchecked** and says "Owner not matched: <name>". A first name that fits one person only counts as a match.
- A row is also unchecked when no project is chosen, or when the due text is not a clear date (the due field is left empty and the original text goes into the description).
- Confirm creates only the checked rows, in one go, as the confirming user (author), with type Task, status Backlog, the description holding the original owner and due text, and a source link. If one row fails the others are kept and the failed row stays in the table with the reason. Cancel creates nothing.
- Afterwards each action item in the notes shows the item's key and status (a chip linking to the item). The Create items button shows how many are still open and is hidden when all have items.

**Journey B: chat message.** In a chat, a message's More actions menu gets "Create item". It opens a small prefilled form: title (the first line of the message, up to 120 characters, editable), description (the whole message), project, assignee (empty), due date (empty). Confirm creates one item. The message then shows a small card under it with key and status (and the title). A message that already has an item shows the card and not the menu action. The card updates when the status changes.

**Source link.** Each created item stores a source: kind (recording or message), the recording or message id, the second in the recording, and who created the item. The item panel shows "From meeting <title> at 12:34" or "From a chat message" as a link. The link and its text are returned by the API and drawn on screen only when the viewer may open the source now (recording: owner, company-visible, or member of the meeting; message: member of the channel). Otherwise the item panel shows nothing about the source, and the API answer has no source field, so the existence of the source is not revealed. The check runs at every read, not once when the item is created.

**Duplicates.** The key of a source is the recording id plus a hash of the normalised action-item text, or the message id. A unique index on it makes a second creation impossible, including two people confirming at the same moment: the second gets "Already created as AIF-12" and the existing key. Editing the title in the table does not change the key.

**Typed key preview.** In chat messages (channels, direct messages and the meeting chat) a token that looks like a project key and a number (letters or digits, a dash, a number, matching an existing project key) is replaced, for readers with `work:read`, by a preview card: key, title, status, assignee. The server decides per reader when the message is loaded. A reader without `work:read`, a key that does not exist, and a deleted item all show the original text, with no hint that an item exists. Previews are shown for at most 5 keys per message. Nothing about the item is stored in the message.

**Agents.** AI agents appear as assignee choices next to people in the table and the form, and can be assigned. An agent calling the existing Work routes creates items as today; this ticket adds no agent-only route. Assigning an agent through this feature follows the same rule as the Work panel.

**Audit and history.** Each created item's history shows "Created from meeting notes" or "Created from a chat message" with the confirming user. Denied attempts are recorded as the Work service already does.

## Journey
1. Sign in as the owner (slot 3). Open CollabIQ, Recordings, the seeded recording "factory-test planning meeting" with notes.
2. On the Summary tab choose "Create items" on the Action items section.
3. Read the review table: one row owner "Ana Analyst" is matched, one owner "Zed Unknown" is unchecked and unassigned, one has no due date. Pick a project for the unchecked rows or leave them unchecked. Press Confirm.
4. See each created action item show its key and status. Press Create items again: only the unchecked, not-created rows are offered.
5. Open an item: see "From meeting ... at mm:ss"; press it and the recording opens at that second.
6. Open the factory-test channel. On a message choose More actions, Create item. Review the prefilled form and Confirm. See the card with key and status under the message.
7. Type the new key in the chat. See the preview card.
8. As `--as 13` (no Work access): open the same chat. See the key as plain text and no preview. Through the API, a viewer who has Work access but cannot open the recording sees the item without any source line.

Expected at the end: the Work project shows the new items with their owners, dates and source lines; nothing was created for rows left unchecked.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1-A16). Reading notes for QA:
- "Cannot read" is the existing `work:read` scope. Work has no per-project read right today (per-project permissions are out of scope in the Work phase 2 spec), so `--as 13` is the viewer without `work:read`. See Rulings.
- Seed data: a recording with notes holding action items (with and without owner, with a due text, one owner that exists as a person, one as an AI agent, one that matches nobody) and a channel named "factory-test ...", both created by the test setup and deleted after. Every item created is titled "factory-test ...".
- The screens added here must pass axe AA in light and dark, work at 390 px, and every action must work by keyboard (same bar as the Work screens).

## Metric
Share of recordings with action items that have at least one Work item created from them (trend up); share of created items that have an assignee and a due date; duplicates blocked (a non-zero count shows the guard is needed); items created from chat messages per week.

## Out of scope
Automatic creation (always a confirmation); two-way title or status sync between the item and the notes or message; creating items from transcripts beyond the existing action items; editing the recording notes from the table; bulk creation from a chat thread; per-project permissions; custom link formats outside keys of existing projects; push to external trackers.

## Risk
- **Database migration (additive):** new tables only: a source-link table (item id, source kind, source id, second, normalised-text hash, creator, time; unique index on kind + source + hash) and nothing else. No existing table changes. Eligible for Atlas approval through `tools/migration-check.py`.
- No change to auth, access policy, settings, secrets, CI or deployment. The source-visibility check reuses the existing recording and channel membership rules; it adds no new rights.

## Rulings
- **"Project they cannot read" means no `work:read`.** Why: Work permissions today are the scopes `work:read` and `work:write`, with no per-project read right. Cost if wrong: if per-project rights arrive later, the preview must call that check too; the preview is built on one server method, so it is one change.
- **Unsure means unchecked.** Unsure = owner text with no or several matches, no project, or an unclear due text. Why: the owner asked for unsure rows unchecked. Cost if wrong: a few extra clicks to check a row.
- **Duplicate key uses the normalised action-item text, not its position.** Why: if notes are regenerated and reordered, a position would point at the wrong item. Cost if wrong: an item whose text was reworded by regeneration can be created twice, once, with a visible new row.
- **The source line is hidden, not shown as "restricted".** Why: a placeholder would reveal that a private meeting or channel exists. Cost if wrong: a viewer cannot tell why an item has no source.
- **"Better after W23 phase 2".** Not a blocker: this ticket needs only the Work items, projects, assignees and the agent rule already in `main`. Cost if wrong: none for this ticket.

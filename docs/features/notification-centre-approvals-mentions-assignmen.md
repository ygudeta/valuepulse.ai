# Notification centre

## User need
Everyone who works in ValuePulse needs one place that tells them what needs them (a request to decide, someone who mentioned them, work assigned to them, an agent that finished or failed, a data job or quality check that failed), so they stop checking several modules to find out.

## Words used here
- **Item**: one notification for one person. It points to a source (approval, chat message, work item, agent run, job or check).
- **Types**: Approval, Mention, Assigned, Agent finished, Agent failed, Failed job or check. The people-facing filter groups the two agent types as "Agents".
- **Visible**: the person can open the source today, using the same permission checks the source module uses.

## Journey
1. Something happens that already raises an event today (an approval request is created, a chat mention is saved, a work item is assigned, an agent run ends, a job or quality check fails). The notification writer adds one item for each person who is a target and can see the source.
2. The person sees a **bell in the top bar** with an unread count (number, capped at "99+"; hidden at zero).
3. They open the **panel** (newest first, 20 items, filter chips by type). Each row shows a type label, a short title, a one-line detail and the age.
4. **Open** goes to the source and marks the item read. Approval items go to the approval request page: the panel has no approve or reject control.
5. They mark one item read or unread, or choose **Mark all read**.
6. They choose **See all** to open the full page `/notifications` (same list, paging, filters, and unread only toggle).
7. They choose **Choose types** to switch each type on or off. Off means no new items of that type are created for them.
8. New items arrive live over the existing hub. If the hub is not connected, the client polls every 60 seconds.

## Rules
- **Reuse events.** The writer is called from the places that already handle these events. No new events are invented and no message, mail or approval behaviour changes.
- **Visibility is checked twice.** When an item is created (only for people who can see the source) and every time a list, a count or a live push is produced (the source is checked again for that person). An item whose source the person can no longer see is not listed, not counted, not pushed and not opened. It is never shown as a "hidden" placeholder, and no title is returned.
- **Stored text is minimal.** An item stores type, source kind and id, actor id, a short title and the created time. For agent and job failures it stores a short reason, never a stack trace, secret or row of data. Title text is shown as plain text.
- **Own items only.** A person can only list, read or change their own items. Other people's item ids return "not found". Company is taken from the token.
- **Not self-noise.** A person is not notified about their own action. An agent action is attributed to the agent ("Report agent"), never to a person.
- **Approvals are linked, not decided.** The item opens the existing approval page. Decisions stay there, with their audit trail.
- **Read state.** Read is per person. "Mark all read" marks only items currently visible to that person and returns the new count.
- **Retention.** Items older than 90 days are removed by the existing cleanup job pattern; unread items are kept at most 200 per person (oldest dropped).
- **Duplicates.** One item per person per source event (same source and event key gives the same item).
- **Preferences.** One row per person per type, default on. A type that is off creates no new items; existing items stay.

## Interface rules
- Bell is a real button with the name "Notifications, N unread" and `aria-expanded`. The panel is a labelled region that closes on Escape and returns focus to the bell.
- New live items are announced once through a polite live region ("1 new notification: Mention"). Polling never announces.
- Every action (open, read/unread, mark all, choose types) is a real button or link with a visible label and a hit area of at least 44 px. Unread is shown by text ("Unread") as well as colour.
- At 360 px width the panel becomes a full-width sheet; nothing scrolls sideways.
- The count shown on the bell, in the panel and on the page come from one server value and agree.

## Data (new tables only)
`Notifications` (person, company, type, source kind and id, event key, actor, title, detail, created, read at) and `NotificationPreferences` (person, type, enabled). Additive migration only; no existing table changes.

## API (all under `/api/notifications`, company from the token)
`GET /` (type, unread only, paging), `GET /count`, `POST /{id}/read`, `POST /{id}/unread`, `POST /read-all`, `GET /preferences`, `PUT /preferences`. Live push: one `notification` message on the existing hub, to the target person only, carrying the new unread count and the item.

## How this beats the market
1. **Agents as colleagues:** "agent finished" and "agent failed" are items of their own, with the result or the reason, and a link to the run.
2. **Approvals stay accountable:** the inbox points at the request; the decision, comment and audit trail stay where they are.
3. **Visibility is rechecked on every read and push:** an item you can no longer see is never listed, counted or sent, so the inbox cannot leak titles.
4. **One set of type switches in the panel,** and a badge and "mark all read" that always match the list.
5. **Built for everyone:** announced to screen readers, every action reachable at 360 px, and a quiet polling fallback when the live connection drops.

## Acceptance criteria
`.factory/acceptance.json` is the checkable list (A1 to A14). User journeys with mockups: `.factory/cuj/cuj.md`.

## Metric
Share of notifications opened within 24 hours of creation (the centre is useful when it is acted on), and the count of notifications created for sources the person could not see (must be zero). Both come from the table and the audit of creation and read events.

## Out of scope
Browser push, email digests, changes to CollabIQ messages or mail, deciding approvals inside the panel, snoozing, per-source muting, sound, and notifying about a person's own actions.

## Risk
Database migration (two new tables, additive). Migration passes `tools/migration-check.py` as additive, so Atlas approves it. No auth, access policy, secrets, settings or CI change. The visibility check calls existing permission code and does not change it.

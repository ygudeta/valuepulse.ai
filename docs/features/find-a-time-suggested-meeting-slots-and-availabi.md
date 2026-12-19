# Find a time: suggested meeting slots and availability polls

## User need
An organizer with 3-6 attendees (company members) wants a time that works for everyone without email back-and-forth. If no time fits, they want to ask the attendees to vote and have the meeting and invites created from the winning slot.

## Journey
1. CollabIQ › Calendar: open the meeting form (Create › Meeting, or click an empty slot). Add 3-6 company members as guests, set the length (e.g. 45 min).
2. Click **Find a time**. Choose the search window (default: next 7 days) and, if wanted, edit working hours (default 9:00-17:00 per person, Monday to Friday).
3. See the best 5 slots, ranked. Each row shows who is free, who is not, and every attendee's local time (and the time-zone label). Use arrow keys to move between slots, Enter to pick.
4. Pick a slot: it fills the date, time and length in the meeting form; the organizer saves and invites go out as today.
5. If no slot fits: a clear empty state names who blocks which hours and what would help (shorter meeting, wider window, vote). Click **Ask people to vote**.
6. The organizer chooses up to 10 candidate slots (pre-filled with the best near misses) and sends the poll. It reaches company members only, through the existing notification and mail paths. No public link exists.
7. Each member opens the poll (from the notification or Calendar › Polls), sees slots in their own time zone, and answers **Yes**, **Maybe** or **No** per slot; they can change answers until the poll is closed.
8. The organizer sees the answer grid with scores (yes counts 2, maybe 1, no 0 for the ranking; not answered counts 0) and picks a slot. The meeting is created and invites are sent to all poll members; the poll closes.

Expected at the end: a meeting on the calendar at the chosen time with invites sent, and no other person's event title was ever shown by this feature beyond what calendar sharing already allows.

## How this beats the market
1. **Best five, ranked, with local times.** The best five slots, who is free and each attendee's local time, from free/busy only. Titles never leave a calendar beyond existing calendar sharing.
2. **No fit becomes a poll in one click.** The same attendee list becomes a company-members-only poll (yes / maybe / no); the organizer's pick creates the meeting and invites. No separate tool, no public link.
3. **Helpful empty state.** Plain words on who blocks which hours and what would unlock a slot.
4. **Keyboard and screen-reader operable, DST-safe.** The slot list and poll grid work fully by keyboard with labelled cells. Daylight-saving shifts are shown explicitly and recurring events count as busy.
5. **Agents with a person in the loop (follow-up, not in this ticket's build unless cheap).** PulseIQ may propose slots or draft poll answers under the asking user's own permissions, marked as AI-made, confirmed by a person before anything is sent. Listed here as direction; not in the acceptance list.

## Design notes (for build)
- Availability uses free/busy only: the server returns busy intervals (start, end), never titles. Existing calendar sharing is unchanged; the new endpoint exposes no more than "busy".
- Busy sources: meetings the person organizes or is invited to (accepted, tentative or not yet answered; declined and cancelled do not block), including expansions of recurring series (existing `CollabRecurrence.Expand`), evaluated in each person's time zone, so a daylight-saving change moves instants correctly.
- Working hours: per-user editable setting, default 9:00-17:00 Mon-Fri in the user's time zone; new table. A person with no row uses the default.
- Slot search: 15-minute step, length 15-240 min, candidates only inside every required attendee's working hours; ranking prefers all free, then most free, then earlier day, then closeness to the middle of working hours. Deterministic.
- New tables only (additive migration): working hours, availability poll, poll slot, poll vote. No existing table changes. Needs `tools/migration-check.py` to pass.
- Company members only: attendees must be users of the tenant; the poll page requires sign-in and membership of the poll's participant list. Non-participants get 404.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1-A14).

## Metric
Share of meetings created through Find a time or poll; fewer than 2 rounds of invite changes per meeting for those; poll response rate within 24 h.

## Out of scope
Rooms and resources; unsynced external calendars and external (non-company) voters; public booking links; agent-proposed slots (direction only); automatic rescheduling of existing meetings; holds placed on attendees' calendars while a poll is open.

## Risk
Database migration, additive (new tables only; Atlas can approve if `tools/migration-check.py` passes). New endpoints read other users' availability: must return busy intervals only. No auth, secrets, CI or deletion changes.

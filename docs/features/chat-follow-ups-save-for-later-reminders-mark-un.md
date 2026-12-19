# Chat follow-ups: save for later, reminders, mark unread, scheduled send and synced drafts

## User need
Anyone who uses chat for daily work needs to deal with a message later without losing it or keeping the tab unread: park it, be reminded at a sensible time, mark it unread, write a message now and send it at the right moment, and start a draft on one browser and finish it on another.

## How this beats the market
1. **Membership is re-checked at send time.** If the sender was removed from the channel before a scheduled message is due, nothing is posted. The message becomes a draft in that channel's composer list, with the reason in plain words.
2. **Right time, exactly once.** Reminders and scheduled messages fire in the person's own time zone, once, even if the service restarts. The confirmation shows the exact local time and zone.
3. **Privacy is explicit.** A saved message from a channel the person has left appears as a titled placeholder ("You no longer have access to this channel") with no message text.
4. **Drafts follow you.** Drafts are stored on the server, so they survive a reload and appear in another browser. Channels holding a draft or a scheduled message are marked in the channel list. Every action works from the keyboard.
5. **Agent-created follow-ups are visible.** When a person asks an AI agent to remind or schedule for them, the item appears in the same Later and Scheduled views, labelled "Created by agent", and can be edited or cancelled like any other. (Creation is by the existing API; no new agent tool UI in this ticket.)

## Journey
1. Open Chat (`/collab/chat`), hover a message in a factory-test channel, open its "More actions" menu.
2. Choose **Save for later**. A toast confirms; the message shows a saved mark.
3. Choose **Remind me** and pick 1 hour, Tomorrow 9:00, Next week or Pick a time. The confirmation names the local time and time zone.
4. Open **Later** in the chat sidebar. It lists Saved and Reminders (with due time); each item has Open in channel and **Done**.
5. On a message choose **Mark unread from here**. That message and everything after it become unread and the channel unread badge returns.
6. In the composer choose **Send later** (next to Send), pick a preset or a time, confirm. The message appears in the **Scheduled** list.
7. In **Scheduled**: edit text, change time, **Send now**, or **Cancel**.
8. At the due time the message posts once, as the person, in the channel; other members see it arrive.
9. Type in the composer and reload or sign in on another browser: the draft is there. The channel row shows a draft marker.
Expected at the end: all follow-ups are findable in Later/Scheduled, nothing fires twice, and no content leaks from channels the person left.

## Design notes for builders
- New tables only (additive migration, checked by `tools/migration-check.py`): saved/reminder items, scheduled messages, drafts. No change to existing tables.
- Scheduling goes through the existing Hangfire job service with a per-item delayed job created at runtime (`BackgroundJob.Schedule`); no change to startup, settings or recurring-job registration. The database row is the source of truth: the job atomically claims the row (status `pending` to `sending`/`fired`) so a duplicate or restarted job does nothing. A sweep for missed items after a restart must use the same claim.
- Due times are stored in UTC with the person's IANA time zone; "Tomorrow 9:00" and "Next week" resolve in that zone at creation time.
- Items are private to their owner; every endpoint scopes by the signed-in user.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.

## Metric
Share of weekly active chat users who use at least one follow-up (save, remind, schedule or draft); share of scheduled messages delivered within 60 seconds of their due time (target 99%); zero duplicate sends.

## Out of scope
Email or mobile push for reminders; recurring messages; scheduling as a thread reply; scheduling for others; new agent UI.

## Risk
Database migration, additive (new tables only): approved by Atlas if `tools/migration-check.py` passes. No auth, settings, startup or CI change.

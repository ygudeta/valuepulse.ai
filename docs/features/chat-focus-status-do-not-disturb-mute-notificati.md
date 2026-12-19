# Chat focus: status, Do not disturb, mute, notification levels and sidebar sections

## User need
A person who belongs to many channels needs to control noise: say what they are doing and when they are not to be disturbed, choose how loud each channel is, group the channels they care about, and clear the unread backlog quickly, with all of it following them to every browser.

CUJs, screen grabs and the user-flow diagram: `.factory/cuj/cuj.md`. Market notes: `.factory/intel-A25-market.md` (local only).

## How this beats the market
1. **One status card, honest to the sender.** Emoji, text, expiry and Do not disturb are set together. Anyone who opens a direct message, the composer or a picker sees "not to be disturbed until <time>", and the message is still delivered, silently.
2. **Muting never hides a mention.** Muted channels send no browser notification and add nothing to the launcher count, but mentions stay marked and counted. The channel menu states the rule in one plain sentence.
3. **Calendar status that respects privacy.** "In a meeting" appears from the person's calendar, never shows the event title, and has one on/off switch in chat settings, stored on the account so it holds in every browser.
4. **Unreads in one scroll.** Every unread conversation, grouped by the person's own sections, with Mark read and next/previous keys.
5. **AI agents respect it too.** An agent that posts into a channel or direct message as a participant checks the recipient's DND and level first; a muted or DND person gets no notification, and the agent is told the message was delivered silently.

## Journey
1. Open Chat (`/collab/chat`). Open the avatar menu, choose **Set status**. Choose an emoji, type text, pick a clear-after time, tick **Do not disturb** and Save.
2. The status appears beside the person's name in the sidebar, message list, member list and @mention/people pickers. When it expires it disappears by itself.
3. Open a channel's menu. Choose **All messages**, **Mentions only** or **Muted**.
4. Star the channel. Create a section, move channels into it, collapse and expand sections.
5. Open **Unreads**. All unread conversations are in one scroll. J/K move, E or **Mark read** marks one read.
6. A second person (--as 15) posts in a muted channel and in a DM to the person on DND. The first person gets no browser notification and no launcher count increase; an @mention stays marked. The second person sees the not-to-be-disturbed banner.
7. In Settings, switch **In a meeting status** off and on. With it on and a calendar event running, the status reads "In a meeting" and shows no title.
8. Sign in from another browser: status, DND, levels, stars and sections are the same.
Expected at the end: noise is controlled, mentions are never lost, and settings are identical everywhere.

## Design notes for builders
- New tables only (additive, checked by `tools/migration-check.py`): per-user chat status/DND/settings (including the calendar-status switch), per-user per-channel level, starred channels, sidebar sections and section membership. No change to existing tables. Everything is scoped to the signed-in user, server-side, so it follows them across browsers.
- Status and DND are readable by other members who may see that person in chat; the calendar-derived status carries a fixed label and a time, never the event title, location or attendees.
- The existing browser `notify` call and the launcher/unread count must go through one decision: suppress when DND is active or the channel is Muted, or Mentions only and the message is not a mention. Mentions of the person are always marked and counted.
- Calendar status is computed from the person's existing calendar events at read time, or by the existing job service; no change to startup or CI.
- Agents' chat posts go through the same decision as human posts.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.

## Metric
Share of weekly active chat users who set a level, star or status; fall in browser notifications per active user; share of mentions still opened within the same time as before (no regression, shows mentions are not lost); share of users who keep the calendar status on.

## Out of scope
Mobile push; email digests; working-hours schedules; any title or detail of a calendar event in the status; changes to existing chat tables.

## Risk
Database migration, additive (new tables only): approved by Atlas if `tools/migration-check.py` passes. No auth, access policy, settings files, startup or CI change.

# One-click huddle in any channel or direct message

Ticket A46 · area: CollabIQ chat and meetings · market research: `.factory/intel-A46-market.md`

## User need
People in the middle of a chat conversation who realise it would be faster to talk. Today they have to schedule a meeting or create an instant one and paste the link. They want to press one button in the conversation they are already in, have the others see who is talking and join, and keep reading the chat while on the call.

## How it works (design in brief)
- A **Huddle** button sits in the header of every channel and DM in CollabIQ chat. Meeting threads are not included.
- Pressing it creates one *huddle* for that conversation and posts a **huddle card** in the thread (a system message from CollabIQ, like the existing recording and notes messages). The card shows "Huddle in progress", the people currently in (names, count) and a **Join** button.
- The call is the existing CollabIQ video room (the embedded video meeting used for instant meetings), opened in a **small call window** docked in the corner of the chat page. The window can be dragged or collapsed, and the chat stays scrollable, readable and typeable behind it. A button opens the full meeting page when someone wants the large view.
- **Camera is off and microphone is on when joining**; the existing device check (pre-join camera and microphone preview and picker) is kept.
- The room name is generated on the server (random, unguessable, not derived from the conversation name or id). It is never put in the card or the API for people who are not members.
- **Join is checked on the server against conversation membership** (channel members, or the two people of a DM; for a public channel, the same rule that lets the person open the channel today). A non-member gets 403 from the join API and receives no room name. The room name is only handed out by the join call.
- **One active huddle per conversation.** Pressing Huddle while one is active joins it instead of creating a second one (the server enforces it, so two people pressing at once end up in the same huddle).
- **When the last person leaves, the huddle ends** and the card changes to "Huddle ended · 12 min · Ana, Bea" (duration, and who took part). Pressing Huddle after that starts a new huddle and a new card.
- **Stale huddles end automatically**: a huddle with nobody in it for 2 minutes, or one that has run longer than 12 hours, or whose people have stopped sending presence, is ended by a background job and the card shows the true duration (to the last time anyone was present). No card keeps saying "live" when nobody is there.
- **DM notification**: when someone starts a huddle in a DM, the other person gets the existing browser notification ("Ana started a huddle") with a click that opens the DM. It follows the conversation's existing mute and do-not-disturb rules: if the recipient muted that DM or is on do not disturb, no notification is shown (the card is still in the thread). Channels do not send a notification, only the card.
- **Take notes** is a checkbox in the call window, **off by default**. Turning it on uses the existing Take notes with PulseIQ flow and its consent step: the person starting it confirms, then everyone in the huddle sees a notes banner ("PulseIQ is taking notes. Started by Ana") for as long as notes are on, and the huddle card shows a "Notes on" mark so people joining later see it before they join. Anyone can leave. When the huddle ends the notes are written by the existing notes service and linked from the thread, with the same visibility rules as other meeting notes. Notes are never started without a person turning them on.

## Journey
1. Open CollabIQ chat, open channel #general (or a DM with a colleague). The header shows a **Huddle** button (headphones icon, label visible, keyboard focusable).
2. Press **Huddle**. The device check opens (camera off, microphone on, devices selectable). Press **Join huddle**.
3. The small call window appears at the bottom right. A card appears in the thread: "Ana started a huddle · In now: Ana · [Join]".
4. A colleague opens the same conversation, sees the card, and presses **Join**. The card now lists both people. In a DM the colleague already got a browser notification (unless the DM is muted).
5. Both keep reading and typing in the chat while the call window stays on top. Optional: one person ticks **Take notes**, confirms in the consent dialog, and both see the notes banner and the "Notes on" mark.
6. Both press **Leave**. The card changes to "Huddle ended · 3 min · Ana, Bea".
7. A person who is not in the conversation cannot join through the API (403, no room name).

Expected at the end: the thread shows one finished card with the duration and participants, nobody is left in the call, and no huddle is active.

## How this beats the market
1. **One huddle per conversation**, always joined from a card that lists who is in, so nobody starts a duplicate call or hunts for the right room.
2. **Membership-checked join on the server, every time.** The room name is random and only handed to members, so a copied link or a guessed name never lets an outsider in.
3. **The thread keeps a record of the call**: when the last person leaves, the card shows how long it lasted and who took part.
4. **Notes are off by default and visible to everyone for the whole call**: a banner while they are on, a mark on the card for people who have not joined yet, using the existing consent flow.
5. **Notification manners and no ghost calls**: a DM huddle notification respects each person's mute and do not disturb, and stale huddles end by themselves.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (items A1 to A16). All of them can be shown on app slot 1 with the owner (token or `--session`), `--as 15` (Ana Analyst) and `--as 13` (Bea Business), using fake media devices. The video server must be running on the slot (the builder verifies first and reports if it is not; a missing video server is an environment problem and is written up as a Ruling).

## Metric
- Share of chat-active people who start or join at least one huddle per week.
- Huddles started per week and median huddle length.
- Share of huddles that end by the last person leaving versus by the stale-huddle job (target: the stale job ends fewer than 5%, otherwise leave-detection is failing).
- Duplicate-huddle attempts handled by the one-per-conversation rule (a count, should be small).
- Share of huddles with notes on (watch for it being high without people knowing, which is a consent problem).

## Out of scope
- Annotation or drawing on shared screens.
- External guests joining a huddle (only people who are members of the conversation).
- Phone ringing or any call to a phone number; ring-style repeated alerts.
- Huddles in meeting threads.
- Recording the video (notes only, through the existing flow). New notes features: notes follow the existing notes service unchanged.
- Notifications for channel huddles (only the card).
- Agents joining or starting a huddle (noted as a future opportunity; not built here).

## Risk
- **Database migration, additive**: one new table `CollabHuddles` (id, channel id, secret room name, started by, started at, ended at, ended reason, last presence time, notes on flag and who turned them on, participants as a list with joined and left times), with a unique index that allows only one row without an end time per channel. Only creates a new table and its indexes and keys. It can pass `tools/migration-check.py` and be approved by Atlas. If the builder finds a way with no table, say so in the PR; the spec prefers the table because one-per-conversation must be enforced by the database and stale-huddle handling needs durable state.
- Touches **access policy**: a new join endpoint that checks conversation membership. The owner approves the PR because of this (risk.sh will flag access/security).
- No secrets, settings, CI or deletion of data. A background job is added (stale-huddle end), which is a startup registration; the builder should reuse an existing hosted-service pattern and mention it in the PR.

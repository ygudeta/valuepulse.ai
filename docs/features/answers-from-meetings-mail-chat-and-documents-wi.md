# Answers from meetings, mail, chat and documents with exact citations

Ticket A23. Critical user journeys, mockup and flow diagram: `.factory/cuj/cuj.md`. Market notes: `.factory/intel-A23-market.md` (local only).

## User need
Anyone who attends meetings needs a straight answer to "what did we decide about X", "what are my action items this week" or "what did I miss in this channel", with the line it came from one click away. Today search finds meetings, recordings and chat messages as separate hits; the person must open and read each one.

## How this beats the market
1. **Every statement is cited, and the citation lands on the spot.** One answer can cite a recording second, a chat message, a wiki page heading and a file page or slide, each opening at that place.
2. **Decisions and action items are kept apart.** Each has an owner and a date. A missing owner or date reads "not stated in the sources"; we never guess.
3. **Cards only on click.** "Add as work card" creates a Work item only when pressed, after a prefilled review, and the item keeps the citation it came from.
4. **Each source keeps its own rule.** A person who was not invited to a meeting gets no content, title, quote or count from it. The answer says in one line that some sources were not available.
5. **The answer says what it used.** If a meeting has no transcript, the answer says it is based on the meeting chat only. Mail is only the asker's own.

## Design
Extend, do not add a parallel path. Today `SearchHub.EnterpriseAsync` calls `InternalSearchService.SearchEverythingAsync`, which already returns meetings, recordings (title and summary), chat messages (`ChatMessageHitsAsync`, visible channels only), the asker's own mail (`MailHitsAsync`), wiki spaces and WorkIQ files, each already filtered by that source's rule. PulseIQ's supervisor already routes questions to the Enterprise target. This ticket adds, on that route:
- **Passage retrieval.** When a question is about what was said or decided, retrieval also reads inside the visible sources: transcript segments of recordings the asker may open (with start second), message bodies (with message id), wiki page text (`ContentText`, with nearest heading), and file text (with page or slide number). It reuses the same visibility checks as the existing hits (recordings: owner, company-visible, or member of the meeting; channels: `VisibleChannelIdsAsync`; wiki: space read rule; files: `WorkIqService.VisibleAsync`; mail: the asker's mailbox only). A source the asker cannot open is dropped before the model sees it.
- **Cited answer composer.** The summariser is given numbered passages only and must cite each statement by number. It returns Decisions and Action items as separate lists with owner and date, or "not stated in the sources". A statement with no citation is removed. If nothing relevant is readable, the answer says so.
- **Citation links.** Each number opens its source: recording at second, `/collab/chat?c=&m=`, wiki page at heading, file at page or slide. The link is built on the server and only for sources the viewer may open.
- **Add as work card.** Reuses the A18 review form and Work service (`work:write`); creates one item per click, titled from the action item, with the citation as its source. No automatic creation.
- **Missing transcript.** Said in the answer, with the source kinds used.
- **Not-available note.** One fixed line when any source was dropped for the asker; never a count, a title or a name.
- **Mail.** Only the asker's own mailbox, as today; mail content is never cited to anyone else and is never stored in the saved answer beyond what the asker's own thread already keeps.

## Journey
1. Sign in as the owner (slot 4). Seed: a "factory-test planning meeting" with a transcript, a recording, a channel "factory-test launch" with messages, a wiki page and a document, all stating a launch date and an action item.
2. Open PulseIQ, ask "what did we decide about the launch date". See a Decisions list with one cited decision.
3. Press the citation for the recording: it opens at the second of the decision. Press the chat citation: the channel opens at the message.
4. Ask "what are my action items from this week". See action items owned by the asker, each with owner, date or "not stated in the sources", and a citation.
5. Press "Add as work card" on one: review the prefilled form, Confirm. See the new item's key. An item left alone creates nothing.
6. Ask "summarise what I missed in this channel". See decisions and action items with message citations.
7. Sign in with `--as 13` (not invited to the meeting): ask the same question. See no content, titles or quotes from the meeting, and the one-line note that some sources were not available.

Expected at the end: cited answers; clicks land on the exact place; 13 learns nothing from the private meeting.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. Notes for QA:
- Seed data and any Work items created are named "factory-test ..." and deleted after.
- New screens pass axe AA in light and dark, work at 390 px, and every control works by keyboard.
- Citation text is the stored source text, never the model's rewording of it.

## Metric
Share of answers where every statement has a citation (target 100%, since uncited statements are removed); citation click-through rate; share of action items added as work cards; answers returning "not stated in the sources" or "not found" (a non-zero rate shows we do not invent); count of sources dropped for permission (never shown to users, tracked in aggregate).

## Out of scope
External connected apps; speaker identification changes; automatic card creation; editing sources; indexing mail for anyone but its owner; new storage of transcripts.

## Risk
- Reads private mail, meetings and chat: the privacy reviewer applies. Permission is checked per source on the server, per asker, at question time, before the model is called.
- No database migration planned (passages are read at question time). If an index is later needed, it is a separate additive ticket.
- Avoid Access/Security-named files; reuse the visibility methods by calling them, not changing them. If a change to access code is unavoidable, write a Ruling.

## Rulings
- **Read passages at question time, no new index.** Why: avoids a migration and a second copy of private text. Cost if wrong: slower answers on big companies; the answer is then limited to recent sources and says so.
- **Hidden sources are not counted or named.** Why: a count reveals that a private meeting exists. Cost if wrong: a user cannot tell why an expected answer is missing; the fixed line still tells them some sources were not available.
- **The "market research" matrix has unverified rows** about other products. Claims here rest only on ValuePulse's own behaviour, not on other products.

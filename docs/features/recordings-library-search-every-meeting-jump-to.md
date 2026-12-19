# Recordings library: search every meeting, jump to the moment, trim and share clips

## User need
Someone who missed meetings wants to find what was decided ("pricing decision") across all recordings they may see, jump to that second, and share just the relevant moment with a channel. A recording's owner wants to cut out the start, end or a middle part without losing the original.

## Journey
Critical user journeys with screen grabs: `.factory/cuj/cuj.md`. Flow: `.factory/diagrams/user-flow.png`.
1. CollabIQ > Recordings (`/collab/recordings`). Type "pricing decision" in the search box, press Enter.
2. Results list each recording the viewer may see, with every matching line (transcript, notes, comments) and the time. Click a time: the recording opens and plays from that second.
3. The owner opens Trim: sets start, end, or cuts a middle range. Skipped ranges show hatched on the timeline and are skipped on play. Undo last trim and Restore original work.
4. Select transcript lines, choose Share clip, pick a channel. The dialog states who can and cannot play the clip. Post. The channel shows a clip card that plays only that range.
Expected at the end: the viewer reached the moment in two clicks from the search; the channel has a clip that plays the chosen range; people without access to the recording get nothing from it.

## How this beats the market
1. One search across titles, transcripts, notes and comments, with the "who may see it" filter applied inside the query, and every matching line shown under its recording with a jump to that second.
2. Trimming stored as skip ranges: the original is never touched, every trim is undoable, and transcript, search, Ask and summary all honour it, so a cut minute cannot reappear in an answer.
3. Before posting, Share clip says in plain words who in the channel can and cannot play it; a clip never gives anyone more access than the recording already allows.
4. PulseIQ answers cite recording moments as the same clickable, post-trim ranges a person would share, under the same access rules.
5. The agent may suggest a clip as a draft for a person to review and post; the draft carries the same access notice.
(Market research: `.factory/intel-A29-market.md`; local notes only.)

## Design notes (for builders)
- Existing: `CollabRecordingService` (list/get/ask/comments, visibility `private`/`company`, plus meeting attendees), player with speed menu and keyboard shortcuts in `CollabRecordings.tsx`. Reuse `VisibleAsync` rules; search must apply the same rule in the query itself (not filter after fetching).
- New tables only: recording trims (recording id, start, end, created by, created at, undone at) and clips (recording id, start, end, channel/message ref, created by). No existing table or column changes.
- A clip card carries only a clip id and range. Title, transcript text and the media are fetched at view time through the recording's visibility check, so access cannot widen.
- Trim effect applied in one place that transcript fetch, search index/query, Ask and summary all call.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. All provable on slot 3 with seeded recordings (a company-visible "factory-test pricing review" with transcript and a private one owned by the owner; `--as 13` for the negative checks).

## Metric
Share of recording views that start from a search hit or clip (jump-in rate), and median time from opening the library to playing the right moment. Healthy: most search sessions end in a click on a matching line.

## Out of scope
Re-encoding or exporting video files, public or external links, filler-word removal, merging recordings, trimming by non-owners.

## Risk
Database migration (additive: new tables only, no change to existing tables), checked by `tools/migration-check.py`. Touches access rules for recordings (search and clip visibility), which is security-relevant: reviewers should check the permission filter on every new endpoint.

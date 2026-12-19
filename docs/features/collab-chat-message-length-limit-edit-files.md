# CollabIQ chat: one message-length limit for post, edit and file posts; channel topic capped

Bug fix (S12181). Market research (`.factory/intel-S12181-market.md`) was not available for this fix ticket; none is needed for a bug fix.

## User need
People in CollabIQ chat expect the same rule everywhere: a message is at most 8,000 characters. Today a new message over the limit is refused, but the same text is accepted when a short message is edited, or when files are posted with a long caption. The over-long text is then sent to every member and indexed for PulseIQ search. Channel topics have no cap at all.

## Journey (reproduces the bug)
1. Sign in as the owner (local app slot). Open CollabIQ chat and create a channel named `factory-test limit`.
2. In the composer, paste 8,001 characters and send. Expected (works today): refused with "Messages are limited to 8,000 characters."
3. Post the message `x`. Open its menu, choose Edit, paste 20,000 characters, Save. Today: saved. After the fix: refused with the same message; the message stays `x`.
4. Attach a small file and write an 8,001-character caption, send. Today: posted. After the fix: refused with the same message; nothing is posted.
5. Open channel settings and set a topic of 251 characters. Today: saved. After the fix: refused with a clear message ("Topics are limited to 250 characters.").
6. Check nothing nearby changed: an 8,000-character message posts, an edit to exactly 8,000 saves, a file post with an 8,000-character caption works, a 250-character topic saves, and an empty or blank edit is still refused.
7. Delete the `factory-test limit` channel.

Expected at the end: all write paths enforce the same limit with the same message; the channel list shows the old topic when an over-long topic is refused.

## Fix (smallest)
- One helper (for example `CleanBody(string?)`) trims the text and throws `CollabException(400, "Messages are limited to 8,000 characters.")` when over the limit; used by `PostAsync`, `EditAsync` and `PostFilesAsync`. Existing messages under the limit behave as before.
- Topic capped at 250 characters, `CollabException` 400, in `CreateChannelAsync` and `UpdateChannelAsync` (both store the topic).
- Code lines in the ticket drifted: current locations are `CollabChatService.cs` PostAsync (~341), PostFilesAsync (~352), UpdateChannelAsync (~213), CreateChannelAsync (~183), EditAsync (~500).

## Acceptance criteria
Mirrors `.factory/acceptance.json`. Tests live in `backend/ValuePulse.Backend.IntegrationTests` next to `CollabAgentMeetingChatTests`; UI items are recorded as the owner on a local slot with a `factory-test` channel, before (bug seen) and after (fixed).

## Metric
Zero messages over 8,000 characters and zero topics over 250 characters stored after the fix (a count query on the slot database); no rise in chat 400 errors for normal messages.

## Out of scope
- Changing the 8,000 limit, or the channel-name rules.
- Cleaning up over-long messages or topics already stored (reported to the owner if any exist).
- The agent-posting path, which already truncates at 8,000.
- Any redesign of the composer or edit box.

## Risk
None of the owner-approval paths (no auth, access, settings, migrations, CI or deletes). Backend service plus tests only, and at most a small frontend message display if the Edit box does not already show the server error.

# CollabIQ: the organizer cannot leave their own meeting chat

Ticket S12182 · fix · severity low

## User need
A person who organizes a meeting needs its chat (messages, recordings, "Recording ready" posts) to stay available to them. Today the organizer can leave that chat through the API and is then locked out for good.

## What is wrong (verified in code)
- `CollabChatService.LeaveAsync` documents "not a direct message or the meeting thread you organized" but only blocks `Kind == "dm"`.
- A meeting chat is a private channel (`Kind = "meeting"`, `Private = true`, `CreatedBy` = organizer).
- After the organizer's membership row is removed, `VisibleAsync` answers 403 "You're not in this conversation."
- `MeetingThreadAsync` returns the existing channel id without adding anyone back, so opening the chat from the meeting leads to that 403 every time.
- The Chat screen shows the Leave button only for `kind == "channel"` (`CollabChat.tsx`, header). So a person cannot reach this through the normal buttons. It happens through a direct `POST .../leave` call (script, other client, old open tab). The fix belongs on the server.

## Journey (reproduces the bug)
1. Sign in as the owner (default recording token or `--session`). Create a meeting "factory-test organizer chat" in Calendar/Meetings with Ana Analyst (userId 15) invited.
2. In Meetings, click the chat icon on the meeting. The meeting chat opens.
3. Leave the chat as the organizer: `POST /api/collab/chat/channels/{id}/leave` (the route behind `collabApi.leave`).
4. Go back to Meetings and click the chat icon again.

Before the fix: step 3 returns `{ok:true}`; step 4 shows an error and the chat cannot open (403 "You're not in this conversation.").
After the fix: step 3 is refused with 400 "You can't leave the chat of a meeting you organize."; step 4 opens the chat normally. Ana (an attendee) can still leave her copy.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 Organizer leave is refused (400, clear message) and they are still a member.
- A2 After the refused leave, the organizer opens the meeting chat from Meetings and sees it, including earlier messages.
- A3 An attendee (`--as 15`) can leave the meeting chat; the organizer and other members are unaffected.
- A4 A normal private channel can still be left by its creator and its members.
- A5 A direct message still cannot be left (400 as before).
- A6 The Chat screen: a meeting chat shows no Leave button; a normal channel still shows it and works.
- A7 Integration test written first (fails before the fix): organizer 400 and still a member; attendee leaves; private channel leave.

## Smallest fix
In `LeaveAsync`: if `c.Kind == "meeting" && c.CreatedBy == userId`, throw `CollabException(400, "You can't leave the chat of a meeting you organize.")`. Attendees may still leave. Optional hardening in `MeetingThreadAsync`: if the organizer is missing from an existing thread, add them back, which repairs chats already locked out.

## How the evidence is recorded
Before and after, in the CollabIQ UI on a local slot, with `factory-test` data deleted at the end. The API call in step 3 is part of the journey, because the UI offers no button for it. The recording shows Meetings, the chat opening, then Meetings again and the chat opening or failing. Steps that cannot be done by clicking are marked as such, not skipped.

## Metric
Count of meeting chats whose organizer is not a member (should be 0), and 403s on the meeting-chat open path.

## Out of scope
- Adding a Leave button to meeting chats, or any redesign.
- Showing an error toast when a normal channel leave fails (the UI has no catch there today).
- Changing who is invited to a meeting chat.

## Risk
None. No auth policy, migration, settings or CI changes. Touches `CollabChatService.cs` and the integration tests only. Owner approval is not needed.

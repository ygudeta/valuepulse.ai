# PulseIQ chat reconnects after a connection drop

## User need
A person asking PulseIQ a question, often while the system is busy, needs the chat to recover when the live connection drops: it should reconnect by itself, or give them a button that works. Today the input can stay on "Connecting…" for minutes and "Try again" is disabled, so the answer is lost.

## Findings from reading the code (to verify while building)
- The hub server options in `backend/ValuePulse.Backend/Program.cs` (AddSignalR, around line 306) set no `KeepAliveInterval` or `ClientTimeoutInterval`, so the 30 s default applies. A slow long-polling client can miss it and the server closes the connection.
- In `frontend/src/modules/home/HomePage.tsx` (around lines 654-690) the dropped-answer "Try again" button is `disabled={!hub.connected}`, and the input placeholder follows `hub.waiting` ("Connecting…") with no end point and no manual way to reconnect.
- Reported cause (from the engineering lead, not yet checked): the browser's WebSocket and server-sent-event transports are refused by the MFA gate (`MfaGateMiddleware`, 403 `mfa_required`) and SignalR falls back to long polling. That is a separate ticket (F10). This fix must work on the long-polling fallback too, and must not depend on F10.

## Journey (reproduces the bug)
1. Sign in to the test tenant and open the home page (PulseIQ chat).
2. Start 5-6 PulseIQ sessions at the same time (separate browser contexts, each its own chat).
3. In each session, ask a question that takes a while to answer.
4. Under the load, at least one session loses its hub connection (the browser console shows "Client hasn't sent a message/ping within the configured ClientTimeoutInterval").
5. Look at that session's chat.

Expected at the end (after the fix):
- The chat reconnects by itself within about 30 s, or, if it cannot, the input shows "Not connected" with a visible, enabled "Reconnect" button (never "Connecting…" for more than about 90 s).
- The "connection dropped before the answer arrived" notice has an enabled "Try again". Clicking it reconnects first, then fetches the saved answer for that question; if the answer was saved it appears, otherwise the question is asked again.
- All 5-6 sessions end with an answer (automatically or after one click), with no page reload.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1-A3 server settings and connection logging; A4-A8 browser behaviour; A9-A10 nothing nearby broke.

## Metric
Share of concurrent PulseIQ sessions (5-6 at a time) that end with an answer: from 2 of 5 today to 5 of 5. Time the input stays on "Connecting…": from over 2.5 min to under 90 s.

## Out of scope
- Fixing the WebSocket refusal in the MFA gate (F10). Do not change `MfaGateMiddleware` or any auth, MFA or access rules in this ticket.
- Making answers faster or reducing the load itself.
- Reconnect behaviour of the other hubs (dashboard, collab) beyond sharing the common client helper if the fix lives there.
- Redesigning the chat screen; only the placeholder text, the Reconnect button and the Try again state change.

## Risk
No paths needing owner approval: no auth, access policy, MFA, secrets, settings files, migrations, CI or deployment. The server timeout change slightly raises memory per idle connection. The MFA gate stays untouched.

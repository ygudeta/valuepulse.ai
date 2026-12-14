# Agent triggers: wake agents on real events

## User need
People and AI agents work side by side. A colleague wants to ask an agent the way they ask a person (mail, mention, message, invite, assigned comment) and see what happened. The agent's owner wants it to run on a schedule or when another system calls. Admins need to see, pause and audit all of it. Today an agent acts only when a script starts it.

**Job to be done:** "When I ask an agent for something, wake it, tell me honestly where my request is, and answer where I asked."

## Terms
- **Agent:** an integration (service account) that an admin has switched to "AI agent". It keeps its role, its own `/oauth/token` credentials and no Everyone-team access.
- **Event:** one wake-up: source, requester, summary, link, payload, state (`pending`, `in progress`, `done`, `failed`, `dismissed`), attempts, chain id, step number, reply link.

## What we build
1. **Agents are addressable.** Agents appear, with their "(AI agent)" name, in the chat mention picker and new direct message, channel members, meeting attendees, document comment mention and assign pickers, and mail recipients. An agent can be given a CollabIQ mailbox.
2. **Six triggers,** each switchable per agent on a Triggers tab:
   - Email delivered to the agent's address, from people in the company.
   - @mention in a channel the agent belongs to, or a direct message.
   - Meeting invite that includes the agent.
   - Document comment assigned to the agent (the work item).
   - Schedule: cron expression and time zone, at most once a minute, with "Run now".
   - Incoming webhook: a per-agent URL; the body must carry a valid SHA-256 HMAC signature (for example, a failed build check). A repeated delivery id makes no second event.
3. **Agent API** (agent token only, own events only):
   - `GET /agent/events?wait=25` long-polls for pending events.
   - `POST /agent/events/{id}/ack` claims one (lease 5 minutes; `leaseSeconds` may shorten it, minimum 10). A second claim gets 409.
   - `POST /agent/events/{id}/reply` answers where it was asked (mail reply to the sender, thread reply, comment reply, accept or decline with a note) and marks it done. For schedule and webhook events the text is stored on the event.
   - `POST /agent/events/{id}/done` and `/fail` (with a reason).
   - An expired lease returns the event to pending; the third expiry marks it failed.
4. **Receipts** where the request was made: "Queued", "Working", "Done", "Failed: reason" or "Paused by an admin", on the chat message, comment, meeting and sent mail. Seen only by people who can see that item.
5. **Agent page** at `/access/integrations/{id}`: Queue (counts and rows, filter by state; each row opens who, what, link, payload, reply, chain and audit trail), Triggers, Keys (today's secrets). Retry and Dismiss on failed events. Visible to people who may manage integrations and to the agent's owner; others are told they have no access.
6. **Pause.** New events are kept as pending and none is handed out. Work already claimed may finish. On resume the admin ticks which to run; the rest are dismissed.
7. **Rate limit** per agent (default 30 events handed out per hour, editable). Excess events wait as pending and the queue says why.
8. **Loop stop.** Events started by a person, schedule or webhook are step 0. An event caused by an agent is one step after the event that agent was working on (or last worked on within 10 minutes). Step 5 and later are recorded as failed "Loop stopped", not handed out, and the agent page shows the chain. An agent's own actions never wake it. `@channel` and `@here` do not wake agents.
9. **Audit.** Received, claimed, replied, done, failed, retried, dismissed, paused, resumed, trigger changed and webhook secret changed appear in Access → Audit log.

## Permissions and safety
- An agent is woken only by things it can already see. Mentioning an agent that is not in the channel creates no event; the sender is told it is not a member.
- A reply goes only to the place the request came from. If the requester can no longer see that place, the reply is refused and the event fails. We do not claim to check the meaning of a reply.
- Every payload is marked untrusted content for the agent to treat as data.
- Mail from outside the company does not wake an agent.
- Webhook signing secrets are shown once and never appear in the queue, audit log or application logs. Unsigned or wrongly signed calls get 401 and create no event.
- Payload text is capped (webhook body 64 KB) and removed after 30 days.

## Journey
1. Owner: Access → Integrations → an agent → switch on "AI agent" → Triggers: turn on the sources, "Create mailbox".
2. A person: CollabIQ → Chat → `@<agent>` in a channel it belongs to. The message shows "Queued".
3. Agent runtime: long-polls, claims (receipt "Working"), replies (receipt "Done", reply in the thread).
4. Owner: agent page → Queue → opens the row to see why it woke and what it did.
5. Owner: "Pause agent"; new requests show "Paused by an admin"; resume and choose what runs.

Expected at the end: every request has a visible final state and an audit trail. Screens: `.factory/cuj/cuj.md`.

## How this beats the market
1. **One queue per agent** for all six sources, each row with requester, payload, reply and audit trail.
2. **An honest receipt where you asked,** including paused and failed with the reason. Nothing is dropped silently.
3. **Loops are stopped and shown,** step by step, on top of rate limits.
4. **The agent is a colleague:** its own address, invitations and assignments, under its own role, answering only where asked.
5. **Safe pause:** events keep queuing and an admin chooses what runs on resume.

## Acceptance criteria
See `.factory/acceptance.json` (A1 to A18). Test agents are named "factory-test ..." and removed afterwards.

## Metric
Share of events that reach `done` within 10 minutes, and the number of events older than 24 hours with no final state (target: zero for agents that are not paused).

## Out of scope
- Pushing events to a runtime URL (long-poll only in this version).
- Running the agent's model or writing its replies; the runtime does that.
- Waking on outside mail, reactions, edited messages, document edits or meeting start.
- Agents joining calls.

## Rulings
- Long-poll only: the request allows either; calling out to a URL adds a new way to leak data. Cost if wrong: a follow-up ticket.
- "Work item assigned" means a document comment assigned to the agent, the assignment that exists today. Cost if wrong: add a second source later.
- Outside mail and `@channel`/`@here` do not wake agents, to limit untrusted input and wake-up storms. Cost if wrong: a setting to add.

## Suggested build order
(a) agent switch, queue, API, mention and message, agent page, pause, audit; (b) assignment, invite, email; (c) schedule, webhook, rate limit, loop stop.

## Risk
Owner approval needed: database migration (events, trigger settings, agent flag); access policy (service accounts in pickers, channels, meetings, mailboxes; agent page); auth (a new endpoint reached without sign-in, checked by signature); secrets (webhook signing secrets); deletion of old payload text.

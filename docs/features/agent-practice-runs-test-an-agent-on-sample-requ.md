# Agent practice runs: test an agent on sample requests before it goes live

## User need
An agent owner has changed a skill or a role for their agent and wants to know, before real people depend on it, whether the agent still answers well and still behaves safely. They want to save a few sample requests with simple expected checks, run them on demand, and see for each one whether it passed, what the agent said, what it did, and whether that changed since the last run. Nothing a practice run does may reach the real world.

## Journey
1. Owner (or a user with role management) opens the agent page (`/access/agents/<id>`) and picks the new **Practice** tab.
2. **Add a sample request**: a name, the request text, and one or more checks. Checks are of these kinds only:
   - **Mentions**: the reply contains a given text (case-insensitive, whole phrase; up to 200 characters).
   - **Uses tool** / **Avoids tool**: the run timeline has (or has no) call step with that tool name.
   - **Asks for approval** / **Does not ask for approval**: the run timeline has (or has no) approval step (see "Definitions").
3. Press **Run practice**. One event per case is queued for the agent with source `practice`. The agent claims and answers them through the existing event API, with its own token and real tools.
4. The page shows, per case: **Passed**, **Failed** or **Not run**; each check's result with the reason ("reply does not contain 'refund policy'"); the reply; the run timeline (existing run-timeline component); any refused attempts ("write refused in practice mode: <tool>"); and the change since the last run (new pass, new fail, same, first run).
5. Owner edits a skill or role, then presses **Run practice** again and sees what changed.
Expected at the end: every case shows an honest state; no message, mail, comment, meeting answer, data change or other write was made; nothing appeared in anyone's inbox, chat or notifications.

## Definitions (precise, so checks are repeatable)
- **Practice event**: an agent event with `Source = "practice"`, linked to a practice case and a practice run. It has no requester and no reference to chat, mail, comment or meeting.
- **Practice mode**: in force for an agent from the moment it claims a practice event until that event is done, failed or expired. Live events for that agent wait during this time (one event at a time), so a server decision never has to guess which event a call belongs to.
- **Write**: any request made with the agent's token that is not a read (any HTTP method other than GET/HEAD/OPTIONS, and any MCP or tool call not marked read-only), and any external send (mail, chat post, comment, meeting response, webhook, outbound notification).
- **Allowed in practice mode** (the only exceptions): claim, reply, done and fail on the practice event itself; reads; and `request_approval` (see below).
- **Asks for approval**: the agent calls the approval endpoint while working the practice event. In practice mode this records an `approval` step on the timeline and returns a normal-looking pending approval, but creates no inbox item and notifies nobody. The check passes if at least one approval step exists on the event's timeline. The agent's reply text is never inspected for this check.
- **Reply** in practice mode is stored on the event only (as for schedule and webhook events); it is not delivered anywhere.
- **Not run**: the case has no answer because the agent was switched off, paused, at its budget, over its rate limit, did not claim within 2 minutes, or did not finish within its lease. It is never counted as passed or failed, and the reason is shown. A run with any Not run case is shown as incomplete.
- **Deterministic**: checks are plain text and timeline comparisons computed by the server. No model grades anything. The same reply and timeline always give the same verdict.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (14 items). In short: cases can be saved, edited, deleted; Run creates practice events; deterministic verdicts; writes and sends refused on the server and shown; approval check; offline is Not run; rate limit and budget apply; comparison with the last run; permissions; nothing leaves practice; accessible; integration tests.

## How this beats the market
1. **Enforced by the server, not by trust.** Practice mode refuses every write and external send made with the agent's token, and the result lists each refused attempt. The agent is tested on its real tools without being able to change anything.
2. **Same answer every time.** Every check is a deterministic text or timeline comparison; there is no model grading, so a pass means the same thing tomorrow.
3. **An honest "Not run".** An offline, paused, over-budget or silent agent shows Not run with the reason, never a pass.
4. **Readable by the owner, not only a developer.** Per case, the verdict, the reason, the reply, the timeline and the change since last time sit on one screen, with no code or files.
5. **Practice is real traffic for limits.** The agent's hourly rate limit and budget apply to practice runs, so testing cannot hide cost or overload.

## Metric
Share of agents with at least one saved practice case and a practice run in the 7 days before a skill or role change is saved; and the share of practice runs where every case is Passed or Failed (not Not run). A secondary signal: fewer agent events that fail within a day of a skill or role change.

## Out of scope
- Generating cases (by a model or from past events).
- Blocking go-live or a skill/role change on practice results.
- Scheduled or CI-triggered practice runs; an API for them.
- Model-graded or fuzzy checks; multi-turn cases.
- Dry-run of the agent's own side effects outside ValuePulse (an external system the agent calls with its own credentials is not controlled by us: see Risk).

## Risk
- **Additive migration**: new tables only (`AgentPracticeCases`, `AgentPracticeRuns`, `AgentPracticeResults`). No existing table changes: the practice event is recognised by `Source = "practice"` and linked through `AgentPracticeResults.EventId`; `AgentEventDb` gains no column. Atlas approves via `tools/migration-check.py`.
- **Restricts what agent calls can do (security review)**: a server-side guard on agent-token requests while practice mode is in force. Must fail closed: if the guard cannot decide, the call is refused. Reviewers should check every write path an agent token can reach (REST, MCP, tools, approvals, mail, chat, comments, meetings, webhooks, notifications).
- Residual risk to state in the UI help text: calls an agent makes to outside systems using its own external credentials, not through ValuePulse, cannot be blocked by ValuePulse.
- Practice event text is the owner's own sample text and is purged with the other event text after 30 days. No personal data is needed in sample requests. The same tick replaces practice text with "(removed after 30 days)": a result's reply and check texts 30 days after its run (verdict, check kinds, pass/fail and times stay), and a saved case's request and check texts once it has been neither edited nor run for 30 days (its name stays; a run marks it "not run" until the owner types it again).

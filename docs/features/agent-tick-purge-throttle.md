# Agent tick purge throttle

Ticket P12201 · area: platform · severity: low · fast-lane candidate (small backend fix), but it needs a failing-first test.

## User need
Admins and operators who self-host ValuePulse. The agent schedule worker ticks every 10 seconds. Each tick also runs the 30-day retention purge: a scan of the agent events table, the run timeline purge and the practice text purge. Retention is counted in days, so this adds constant database load for nothing. In the dev log it shows as 16,112 agent-event SELECTs, 8,056 runs of the stale-events WHERE clause and 12 "too many clients already" errors from the shared Postgres. Nothing visible breaks, which is why severity is low. The people harmed are anyone sharing that database.

## Journey (reproduces the bug)
1. Start the app slot with an agent that has a schedule on (for example a "factory-test" agent with cron `* * * * *`). Leave it idle for 2 minutes.
2. Count agent-event SELECTs and runs of the stale-events query (`a.CreatedAt < @__old_0`) in the backend log for one minute. **Before:** about 6 purge scans per minute (one per tick, 6 ticks), plus the run and practice purges. **After:** at most 1 in the first minute after start and none in the minutes that follow, until an hour has passed.
3. Open the agent's timeline / schedule page (Agents, then the agent, then Runs) and watch for the next minute boundary. The scheduled run appears within one tick (10 seconds) of its due time, both before and after the change.
4. Insert one agent event dated 31 days ago, with text in its payload, and wait for the next purge. It is redacted at the next due purge, not at the next tick.

Expected at the end: the schedule fires on time exactly as before. The purge scans run once per hour. Events older than 30 days are still redacted, within one hour of becoming eligible.

## Design (smallest fix)
- `TickAsync` keeps `ExpireAsync` and the schedule check on every call.
- The purge block (stale-events redaction, `AgentRunRecorder.PurgeAsync`, `AgentPracticeService.PurgeAsync`) runs only when at least `PurgeInterval` (constant, 1 hour) has passed since the last purge.
- The last-purge time lives in a place that survives the per-tick service scope (the worker creates a new scope each tick), so a static field or a singleton. The clock is injectable so tests control time.
- First tick after process start purges (nothing recorded yet). The time is recorded after the purge finishes. If the purge throws, the time is not recorded, so the next tick retries.
- Constraint from rule 3: existing tests (`AgentTriggerTests`, `AgentPracticeTests`, `AgentRunTimelineTests`) call `TickAsync` repeatedly in one process and expect an immediate purge. They cannot be edited. So the throttle must not leak between tests. Preferred: a singleton throttle service registered in `Program.cs` and resolved optionally; when it is absent (tests that build `AgentEventService` by hand) the purge runs every call as today. A static field shared across the test process would break those tests and is not acceptable unless they stay green.
- Concurrency: if two workers or ticks overlap, running the purge twice is harmless (idempotent redaction); no lock is required.

## How this beats the market
1. Retention runs on its own slow clock, so a busy schedule loop never adds database load for housekeeping.
2. Scheduling latency is unchanged: due runs still start within one 10-second tick.
3. The purge interval is a single named constant, easy for a self-hoster to find and tune later.
4. Retention stays a hard guarantee: 30 days of text plus at most 1 hour, and a failed purge is retried on the next tick.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. Every item can be shown on a local slot or in the test projects.

- A1: first `TickAsync` after start redacts a 31-day-old event, run step and practice text.
- A2: a second `TickAsync` straight after runs no stale-events query (counted with an EF command interceptor), and a freshly inserted 31-day-old event stays unredacted.
- A3: after the clock advances 1 hour, the next `TickAsync` redacts that event.
- A4: schedules fire on every tick, including ticks where the purge is skipped.
- A5: `ExpireAsync` still runs on every tick.
- A6: a failed purge is retried on the next tick.
- A7: existing tests that call `TickAsync` stay green unedited.
- A8: backend log, one minute of an idle slot: agent-event stale-scan count drops from about 6 to 0 (after the first), recorded before and after.
- A9: UI: the agent's Runs page shows a scheduled run starting within 10 seconds of its due minute, after the change.

## Metric
Agent-event SELECTs per minute from the schedule worker on an idle slot: from about 6 purge scans per minute to about 1 per hour. "Too many clients already" errors attributable to the worker: 0.

## Out of scope
- Changing the 30-day retention period or what gets redacted.
- Changing the 10-second tick, schedule semantics or `ExpireAsync`.
- Making the interval a user setting.
- Changing how events are indexed. Adding an index would need a migration and is a separate ticket.

## Risk
Touches `AgentEventService.cs` and possibly `Program.cs` (one service registration, no startup order change). No auth, access, secrets, migrations, CI or data-deleting paths: the purge redacts the same rows as before, only less often. Owner approval not needed.

# System health: which connections, engines, jobs and agents are failing and why

## User need
An admin of a self-hosted install needs to find the broken part without reading container logs: which store, connection, engine, job or agent failed, why in plain words, and what to do next.

## Journey
1. Admin opens Admin, System health.
2. Page shows cached rows: database, graph store, vector store, SQL helper, solver, voice, mail and meetings; each data connection; each engine; recent failed jobs and agent events.
3. Each row shows state (Healthy, Failing or Not set up), last checked, a plain cause, a suggested fix, and Check now.
4. Admin clicks Check now on a row; that one check runs with a timeout, the row updates.
5. A failed job or agent event row links to the connection or engine behind it.
Expected at the end: the admin knows what is broken, why, and the next step. See `.factory/cuj/cuj.md`.

## Rules for behaviour
- **Access:** reuse an existing admin-level permission; no new permission and no settings change. Anyone without it (for example user 13) is refused by the API and the page.
- **On demand, cached:** results are cached for a short time; opening the page reads the cache and runs nothing slow. Check now refreshes one row. Every check has a timeout (10 s), and a timeout is reported as Failing with a plain cause. No new background service or scheduler.
- **States:** Not set up (nothing configured) is never shown as Failing, and has a "Set it up" link.
- **Redaction:** causes come from a fixed vocabulary of plain messages. Credentials, connection strings, hostnames with passwords, tokens and stack traces are never returned by the API or shown in the UI, including in error cases.
- **Jobs and agents:** only recent failures are listed (last 7 days, newest first, capped), each with a plain cause and the related connection or engine when known.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.

## How this beats the market
1. One page covers connections, engines, stores, jobs and agent events with the same three states.
2. "Not set up" is its own state with a "Set it up" link, so unconfigured features are never red.
3. Every row has a plain cause and one suggested fix beside it, from a fixed redacted vocabulary.
4. Per-row Check now is bounded, cached and timed out, with no scheduler to operate.
5. Failed agent events and jobs link to the connection or engine that caused them.

## Metric
Share of failing rows where the admin follows the suggested fix and the next Check now is Healthy; fewer support questions that need container logs.

## Out of scope
Alerting, metric history, restarting services, editing connections from this page, scheduled checks.

## Risk
None intended. No auth, access policy, settings, migrations or CI changes: a read-only admin endpoint behind an existing permission, with an in-memory cache.

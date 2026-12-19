# Freshness and volume monitors with incidents and warnings on dashboards (A36)

## User need
A data owner wants to know when a table stops updating or its row count moves outside normal, without waiting for a profile run. A board viewer wants to be told at the moment of use when the numbers on screen may be stale. Today quality checks learn from profile runs only, and viewers get no stale-data warning.

## Journey
See `.factory/cuj/cuj.md` (screen grabs, user-flow diagram).
1. Owner opens a table or product and turns on **Monitor**.
2. Sets freshness: maximum age, from a chosen timestamp column or from platform metadata.
3. Sets row volume: learned bounds or fixed min/max. Sets a check schedule.
4. On BigQuery or Snowflake the panel shows an estimated cost per day before **Enable**. On Postgres no cost estimate is needed.
5. Table goes stale or volume leaves its bounds: the next check opens one incident in the existing quality inbox and notifies the owner once. Repeat breaches fold into the same open incident.
6. Boards, KPIs and answer cards built on that table show a "Data may be out of date" badge.
7. Owner may snooze the incident for a set time (1 h, 4 h, 24 h, 1 week). Snooze stops further notices; the badge stays while the data really is stale.
8. Rows arrive and the next check is within limits: the incident closes and the badge goes. A history chart on the monitor shows data age and row count against the limits.
Expected at the end: no open incident, no badge, history showing the breach and recovery.

## How this beats the market
1. The warning reaches the viewer: a "Data may be out of date" badge on every board, KPI and answer card built on a breached table, not only an alert to the data team.
2. The badge respects permissions: it says the data may be stale but names no source, table or connection to anyone who cannot see them.
3. Cost before commitment: an estimate (checks per day, bytes or credits) is shown before Monitor is enabled on BigQuery or Snowflake; checks use metadata or one aggregate query, never a table scan.
4. A full incident life cycle in one inbox: one incident per breach, repeats folded in, owner notified, closed automatically on recovery, with an expiring snooze and a history chart against the bounds.
5. PulseIQ answers on a breached table carry the same warning in text, so a chat answer is not more trusting than the board.

## Design notes
- Checks: platform metadata where available; otherwise one aggregate query (`MAX(<timestamp>)`, `COUNT(*)`). No row data is read or stored. Learned volume bounds come from the monitor's own check history.
- Dedupe: at most one open incident per monitor and breach type.
- Badge: the existing "data warnings" chip on boards is the nearest current UI; the new badge is a separate, permission-aware signal and does not leak names through text, tooltip, attributes or API payload.
- Reuses the existing quality inbox (`QualityInbox.tsx`) and owner notification path; no new inbox.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1-A15). Test data: a `factory-test` Postgres table with a short threshold (see `tools/factory-test-data.mjs`), as owner, and `--as 13` (Bea Business) for the viewer without source access.

## Metric
Share of breaches that open exactly one incident (target 100%); time from a table going stale to the owner being notified (within one schedule interval); share of stale-table board views that carry the badge.

## Out of scope
Distribution monitors, paging integrations (PagerDuty and similar), automatic fixing of the pipeline, monitors on views where no timestamp column exists (the panel says metadata is unavailable).

## Risk
Likely touches a database migration (new monitor, check-history tables). An additive migration passes `tools/migration-check.py` and needs no owner approval; any change to an existing table, or to access or permission logic, needs the owner. Ticket risk is marked "none"; the builder must re-run `tools/risk.sh`.

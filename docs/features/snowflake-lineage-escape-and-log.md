# Snowflake lineage: escape object names and report failures (P12221)

## User need
A data steward or analyst opens the Lineage tab of a Snowflake table to see what feeds it and what depends on it. They need two things to be true: (1) tables whose names contain a quote (for example `O'Brien`) still get correct lineage and never alter the query sent to Snowflake; (2) when ValuePulse could not read lineage from Snowflake, the tab says so, instead of looking exactly like "this table has no upstream or downstream objects". A false "no dependencies" can lead someone to drop or change a table that other things rely on.

## Today's behaviour (the bug)
- `SnowflakeLineageClient.GetFullLineage_Preview` puts the object name and domain between single quotes in the `GET_LINEAGE` SQL with no escaping. A name containing `'` breaks the query or changes it.
- When the call fails (dev log: `ERROR calling SNOWFLAKE.CORE.GET_LINEAGE ... Executing command on a non-opened connection`, five times per direction), the catch writes only to `Console` and returns an empty list. Nothing is logged through `ILogger`, and the caller cannot tell "no lineage" from "could not read lineage".
- In `SnowflakeRepository` an empty result stores no lineage, so the Lineage tab shows the same empty state as a table with genuinely no lineage.

## Journey (reproduces the bug; same journey is the "after" check)
Uses a factory-test Snowflake connection whose credentials point at an unreachable account (connection is down), with a scanned table. If a scanned Snowflake table cannot be produced on the slot, QA proves items A1-A5 by unit test and records the UI items on whatever existing table the builder can seed with the stored flag (builder documents which in the evidence).
1. Sign in to the app slot as the owner and open Explorer, then a Snowflake table (for example `factory-test-orders`).
2. Open the **Lineage** tab.
3. Run (or re-run) the scan of that Snowflake connection so lineage is fetched while the connection is down.
4. Re-open the **Lineage** tab.

Expected before the fix: the tab shows an ordinary empty lineage state ("no upstream or downstream"), with no warning; the backend log has only console lines.
Expected after the fix: the tab shows a clear notice such as "Lineage is currently unavailable for this table. It could not be read from Snowflake. This does not mean the table has no dependencies." The backend log has a Warning per failed direction with the direction and the error.

## Fix (smallest)
1. Build the SQL with a helper that doubles every single quote in the object name, the domain and the direction (`O'Brien` becomes `O''Brien`). Backslashes are left as-is (Snowflake single-quoted strings treat `\` as an escape, so also double `\` to be safe; builder confirms against the Snowflake string-literal rules). Expose the helper so a unit test can assert the generated SQL without a live connection.
2. Replace `Console.WriteLine` error output in the catch with `ILogger` at Warning, with the object name, direction and exception. The client currently has no logger: take an optional `ILogger` in the constructor (`SnowflakeRepository` already has `_logger`) so existing call sites keep compiling.
3. Return a result that carries an `Unavailable` flag, set when both directions fail. One failing direction is logged but is not "unavailable"; the other direction's rows are still returned.
4. `SnowflakeRepository` stores the flag on the table lineage (`TableLineageResponse`, new nullable bool `LineageUnavailable`) even when there are no relationships, and the Lineage tab renders the notice when it is set. The flag is cleared by the next scan where lineage is read successfully, including a successful empty result.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 (test): an object name `DB.SCH.O'Brien` produces SQL containing `O''BRIEN` and no unescaped quote; written first and seen failing.
- A2 (test): a name such as `X'); DROP TABLE T; --` stays inside one string literal in the generated SQL.
- A3 (test): with a connection that cannot be opened, both directions fail, an Unavailable flag is returned, relationships are empty.
- A4 (test): with one direction failing and one succeeding, rows from the good direction are returned and Unavailable is false.
- A5 (test): each failed direction writes one Warning through `ILogger` containing the direction and error; nothing is written to Console for the error.
- A6 (ui): with the connection down, the Lineage tab of a Snowflake table shows the "lineage unavailable" notice, not the plain empty state.
- A7 (ui): for a table with real lineage (or a successful empty result), no notice is shown and the existing graph/list is unchanged.
- A8 (test): after a later successful scan the stored flag is cleared.
- A9 (test/ui): lineage for other connectors (not Snowflake) and the existing Snowflake lineage tests behave as before.
- A10: build and the affected test projects pass.

## Metric
Count of Warning log lines "Snowflake lineage failed" per day, and the number of tables flagged unavailable. A flagged table that turns healthy after the next scan shows the notice clears. No more support questions of the form "lineage is empty but I know it has parents".

## Out of scope
- Fixing why the connection was not open (separate ticket; the log suggests `OpenConnectionAsync` is not awaited on that path, to be noted for oncall).
- Changing the other lineage methods, column lineage, or the preview-function dependency.
- Redesign of the Lineage tab: add the notice in place only.
- Retrying failed calls.

## Risk
No auth, access, secrets, settings, migration, CI or delete paths. The lineage flag is added to a JSON-stored response, so no database migration. Note: the generated SQL changes only for names with quotes or backslashes. Risk: low.

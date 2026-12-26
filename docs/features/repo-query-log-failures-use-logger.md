# MySQL and Databricks query-log failures go to the app logger (P12261)

## User need
The on-call engineer and the admin who will use the planned System health page need to see when ValuePulse could not write a QueryLog entry. Today, for MySQL-style and Databricks products, the failure is a bare `Console.Error` text line: no exception type, no stack, no log level, so it does not show in structured logs or filters (470 such lines in one dev log). BigQuery already logs it properly. The user's query itself succeeded, so the user must see no change.

## Journey (reproduces the bug)
1. Sign in to a local app slot and open a product on a MySQL-style source (e.g. Formula 1 or California Schools, which are served by the local sample databases). Databricks products cannot be used on the slots now (403 is an environment problem), so Databricks is proved by test only.
2. Open the Explorer table view of a table and let it load rows.
3. Make the QueryLog write fail: in a unit test, the SQL parse client (`ISqlGlotClient`) throws; on a slot, stop the SQL parse service.
4. Expected today (bug): the rows still show, but the only trace is `[LOGGING ERROR] <message>` on the console; the app logger receives nothing.
5. Expected after the fix: the rows still show, and the app logger receives exactly one warning with the exception attached, the message names the connection platform, and nothing is written to `Console.Error`.

## Behaviour after the fix
- `MySQLRepository` (query-log `catch`, about line 430) and `DatabricksRepository` (about line 911) call `_logger.LogWarning(logEx, "Failed to write QueryLog entry for {Platform} query", <connection platform name>)`.
- Level is Warning, not Error, because the query itself succeeded (BigQuery uses LogError; aligning it is out of scope).
- The query result returned to the caller is unchanged.
- The message and parameters contain no SQL text, no user prompt and no connection details (only the platform name), so no personal data enters the logs.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 Unit test (written first, fails on main): MySQL repository with a throwing parse client logs one warning carrying that exception and the platform name; the result still has its rows.
- A2 Same test for the Databricks repository.
- A3 Nothing is written to `Console.Error` for these failures in either repository.
- A4 No change when logging succeeds: no warning logged, the QueryLog write still happens once.
- A5 UI: Explorer table view on a local MySQL-style product still shows rows (before and after recording).
- A6 Existing repository tests and the backend build pass unchanged.

## Metric
`[LOGGING ERROR]` lines on the console drop to zero; the same failures appear as Warning entries with an exception in the structured log.

## Out of scope
- The `$.ast ... Dictionary` JsonException seen 4150 times: does not reproduce on current main (JsonElement is used; P12181 test exists); not filed.
- Other `Console.Error.WriteLine` calls (e.g. `[SQL EXECUTION ERROR]`), other platforms, BigQuery's level, the System health page itself.
- Any UI change.

## Risk
None: no auth, access, secrets, settings, migrations, CI or deletes. Backend-only, two files plus one test file.

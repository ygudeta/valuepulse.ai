# SQL parse responses deserialize whatever shape `ast` has (P12181)

## User need
Anyone who runs a saved query in Explorer (and the KPI jobs and the SQL validation agent behind the scenes). Today
every parsed query makes a failed round trip: the SQL service returns `ast` as a list (newer sqlglot dump format), the
.NET client expects an object, and `System.Text.Json` throws `The JSON value could not be converted to
Dictionary<string,object>. Path: $.ast`. Query-type detection then silently falls back to a text guess, the dev log
fills with thousands of errors that hide real problems, and callers of ParseAndValidate/ScoreQuery can fail outright.

## Root cause
`ParseResponse`, `ParseAndValidateResponse` and `ScoreQueryResponse` in
`backend/ValuePulse.Backend.Connectors/SqLGlot/SqlGlotClient.cs` (about lines 442, 470, 479) declare
`Ast` as `Dictionary<string, object>`. The service (`backend/sqlglot_api/service.py`, models typed `Optional[Any]`,
sqlglot unpinned) may return an object or a list. `DetermineQueryTypeAsync` (about lines 314-335) is the only reader of `.Ast`.

## Fix (smallest)
1. Declare `Ast` as `System.Text.Json.JsonElement?` in the three response classes, so any JSON shape deserializes.
2. `DetermineQueryTypeAsync` reads `class` from the object, or from the first element of the array when `ast` is a list,
   and maps it with the existing `MapSqlClass`. Missing, empty, null or unexpected shapes use the existing text fallback
   quietly (no exception).
3. Unit-test first (must fail before the fix): a `ParseResponse` with `"ast": [{"class": "Select"}]` and one with
   `"ast": {"class": "Select"}` both give `QueryLogType.Select` from `DetermineQueryTypeAsync` without calling the fallback.
Do not pin sqlglot or change the Python service (out of scope).

## Journey (reproduces the bug)
1. Sign in on the app slot; open Explorer and open a saved query on a local sample product (e.g. the Formula 1 board).
2. Run the saved query.
3. Before the fix: the backend log shows `JsonException ... Path: $.ast` and "Could not parse SQL for query type
   determination, using fallback" for that run.
4. After the fix: the run succeeds, the query type is recorded in query history, and the log has no `$.ast` exception.
Expected at the end: result rows shown, history entry has the correct type (Select for a SELECT), and a clean log.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 failing-first unit test, list-shaped `ast` returns Select without fallback.
- A2 unit test, object-shaped `ast` returns Select without fallback.
- A3 insert, update, delete, create and an empty or missing `ast` still map correctly (fallback only when no class is found).
- A4 `ParseAndValidateResponse` and `ScoreQueryResponse` deserialize both shapes.
- A5 UI: running a saved query in Explorer records its type in query history.
- A6 After running it, the slot's backend log has no `$.ast` JsonException or "using fallback" warning for that run.
- A7 Nearby behaviour intact: existing backend tests for the Connectors and Repository projects still pass.

## Metric
Count of `JsonException ... Path: $.ast` log lines per day goes from thousands to zero; share of query-history rows
typed by the parser (not the fallback) goes up.

## Out of scope
Pinning sqlglot, changing the Python service, redesigning query-type detection, other fallbacks, any UI change.

## Risk
None of the owner-approval paths (no auth, access, secrets, settings, migrations, CI or deletes). Touches
`SqlGlotClient.cs` and a new unit test only.

## How this beats the market
Not applicable: this is a bug fix with no new user-facing feature. (No market research file was needed.)

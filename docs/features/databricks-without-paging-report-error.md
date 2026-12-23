# Databricks run-without-paging query reports its error

## User need
Anyone whose question, report or verified answer runs through a Databricks product without paging (`DatabricksRepository.ExecuteQueryWithoutPaging`) and the query fails (warehouse error, or the safety check blocks the SQL). Today the caller gets a `QueryModel` with no output, no `Success=false` and no reason, so the product cannot tell the person what went wrong. On-call also sees the failure in the dev log under the wrong label (`[LOGGING ERROR] Failed to log query`).

## Market research
Scout's file `.factory/intel-P12231-market.md` is not present, and none is needed for an internal error-handling fix. No "beats the market" section for this reason.

## Journey (reproduces the bug)
A UI recording is not possible: the Databricks login is expired and the connection answers 403 (an environment problem). The journey is therefore run as a test at the repository level:
1. Build a `DatabricksRepository` with a SQL-safety client that returns `false` for the query (the guard throws before any warehouse call).
2. Call `ExecuteQueryWithoutPaging` with a Databricks connection and any `SELECT`.
3. Read the returned `QueryModel`.

Expected at the end (today it fails): `Success` is `false` and `ErrorMessage` says the query was blocked ("Unsafe SQL query detected. Execution has been blocked."). On `main` both are unset (`Success` false by default, `ErrorMessage` null).

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1: blocked query returns `Success=false`, `ErrorMessage` mentions the query was blocked (test fails on `main`, passes on the branch).
- A2: warehouse failure returns `Success=false` and `ErrorMessage` equal to the exception message, with `EndTimeUtc` and `ExecutionTimeMs` set.
- A3: the failure is logged through `_logger` with a correct message (for example "SQL execution failed"), not `Console.Error` "[LOGGING ERROR]"; the log carries no SQL text or user data.
- A4: the audit log (`LogQueryAsync`) is still written with `success=false` and the error message.
- A5: a successful run is unchanged: `Success=true`, no `ErrorMessage`, output filled.
- A6: `ExecuteQuery` and `ExecuteProfilingQuery` behave as before (existing tests pass untouched); build and affected tests pass.

## Metric
Zero without-paging failures that return a `QueryModel` with `Success=false` and an empty `ErrorMessage`; no `[LOGGING ERROR] Failed to log query` lines for query failures in the dev log.

## Out of scope
- Any change to `ExecuteQuery`, `ExecuteProfilingQuery`, `StreamArrowAsync` or the safety check itself.
- Changing how callers show the error (they already read `ErrorMessage` from the sibling methods).
- The expired Databricks login.
- Cleaning up other `Console.Error` calls.

## Risk
None of the owner-approval paths (no auth, access policy, secrets, settings, migrations, CI or deletes). Touches `backend/ValuePulse.Backend.Repository/Repository/DatabricksRepository.cs` and adds a test. Note: the guard is a security check; the fix only reports its result and does not change what is blocked.

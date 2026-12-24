# DecisionIQ scenario filters: backslash in a text value

## User need
An analyst scoping a DecisionIQ scenario on a Databricks, MySQL, Spark or BigQuery backed product types a text value that contains a backslash (a code like `AB\`, a Windows path). The run must filter on exactly that text. Today it fails with a SQL error, and a crafted value can end the SQL string early and run extra SQL against the customer's warehouse. Data leaders need to trust that a filter value is only ever a value.

## Cause
`RowFilters.Literal` (DecisionIqRowFilters.cs, text branch) escapes only the single quote (`'` becomes `''`). On targets where backslash is an escape character inside a string literal (mysql, databricks, spark, bigquery, the same targets `Quote()` already gives backticks), `\'` is read as an escaped quote, so the string does not end where intended.

## Journey
1. Open a DecisionIQ product built on a local sample database (e.g. Formula 1 board /bi/2868822) and start a new scenario.
2. Add a scope filter on a text column: operator `=` (then also `in`), value `B6\` (ends in a backslash).
3. Run the scenario.
4. Repeat with the value `x\' OR 1=1 --`.
5. Repeat with an ordinary value (`B6`) and with a value containing a single quote (`O'Brien`).

Before the fix, on a source whose dialect treats backslash as an escape, step 3 fails with a SQL error and step 4 can change the meaning of the query. After the fix, step 3 runs and returns the (possibly empty) matching rows without error, step 4 matches nothing and runs no extra SQL, and step 5 behaves as before.

Note: the local sample databases are Postgres, where backslash is not special. The UI recording therefore proves "nothing nearby broke" (the run succeeds with a trailing backslash value, ordinary and quoted values unchanged). The dialect behaviour for mysql, databricks, spark and bigquery is proven by the unit test on the rendered WHERE text. Databricks is not usable for journeys (403, environment problem).

## Expected rendering
For text values, the literal rendered by `RowFilters.Where`:

| target | `B6\` | `x\' OR 1=1 --` |
|---|---|---|
| mysql, databricks, spark, bigquery | `'B6\\'` | `'x\\'' OR 1=1 --'` |
| postgres, sqlserver, trino, duckdb and others | `'B6\'` (unchanged) | `'x\'' OR 1=1 --'` (unchanged) |

In the first row the backslash is doubled first, then the quote rule applies, so the string cannot end early.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. A1 and A2 are the failing-first unit test, A3 to A5 the UI journey on a local sample product, A6 the regression guard.

## Metric
Scenario runs with a text filter that fail with a SQL syntax error on mysql/databricks/spark/bigquery sources: zero. Filter values never appear outside a quoted literal in the rendered query.

## Out of scope
- Other literal kinds (numbers, dates are already parsed and re-formatted, not copied).
- Escaping for dialects not listed (kept as they are).
- Switching to parameterised queries.
- Any change to the filter UI or to `Describe` text.

## Risk
Touches `backend/ValuePulse.Backend/Services/DecisionIq/DecisionIqRowFilters.cs` only, plus a new test file. No auth, access policy, secrets, settings, migrations, CI or deletes. The change tightens security (SQL injection) and is small, so it merges on green gates.

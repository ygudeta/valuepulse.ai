# DecisionIQ scenario filters: whole-day meaning for `!=`, `>`, `in` and `not_in` on date-and-time columns

## User need
An analyst scoping a DecisionIQ scenario on a product whose date column also holds a time (a timestamp) types a plain day, for example `flight_date != 2026-09-25`. They expect the whole day to be left out. Today only rows stamped exactly at midnight are left out, so the scenario quietly keeps (or drops) the wrong rows. The run steps still print `flight_date != 2026-09-25`, so the scope looks right while the numbers are wrong. Data leaders need the rows in a scenario to match the words that describe it.

## Cause
In `Condition()` (`DecisionIqRowFilters.cs`), a date-only value on a `datetime` or `timestamp` column is widened to the whole day for `=`, `<=` and `between` only (the `DayOnly` handling). The other operators use the day as the literal midnight:

| operator | rendered today | what it really does |
|---|---|---|
| `!=` | `col <> TIMESTAMP '2026-09-25 00:00:00'` | removes only midnight rows; the rest of the 25th stays |
| `>` | `col > TIMESTAMP '2026-09-25 00:00:00'` | keeps every row after midnight on the 25th |
| `in` | `col IN (TIMESTAMP '2026-09-25 00:00:00')` | matches only midnight rows |
| `not_in` | `col NOT IN (...)` | excludes only midnight rows |

`>=` and `<` already behave as a user expects with a plain day (`>= day start`, `< day start`) and stay as they are.

## Expected rendering
Applies only when the column kind is `datetime` or `timestamp` and a value is a plain day (10 characters, `yyyy-MM-dd`). `D` is the day start, `N` the next day start, both in the column's own literal style.

| operator | rendered |
|---|---|
| `!=` D | `(col < D OR col >= N)` |
| `>` D | `col >= N` |
| `>=` D, `<` D | unchanged (`col >= D`, `col < D`) |
| `=`, `<=`, `between` | unchanged |
| `in` (D1, D2, ...) | `((col >= D1 AND col < N1) OR (col >= D2 AND col < N2) ...)` |
| `not_in` (D1, D2, ...) | `((col < D1 OR col >= N1) AND (col < D2 OR col >= N2) ...)` |

Details:
- Any rendering that contains `OR` is wrapped in parentheses, because `Where()` joins filters with `AND`.
- In an `in` / `not_in` list, a value that carries a time (`2026-09-25 13:30:00`) is still matched exactly. Day-only and exact values may be mixed; each value is treated on its own.
- Columns of kind `date` (and text, number) render exactly as before for every operator.
- `Describe()` text and the validation rules do not change.

## Journey
1. Open a DecisionIQ product built on a local sample database that has a timestamp column with several rows per day (local Postgres sample products, e.g. California Schools, Financial or Formula 1 where a timestamp column exists; the builder names the product and column in the evidence) and start a new scenario.
2. Add a scope filter on the timestamp column: `=` a day that has intraday rows. Run it. Note the row count in the run step (call it E).
3. Change the filter to `!=` that same day. Run it. Note the count (call it X).
4. Change the filter to `>` that day and run (G), then `in` with that day (I), then `not_in` with that day (N).
5. With no filter, note the total row count (T).
6. Repeat the `=`, `!=` and a `>=` run on a `date` (no time) column of a sample product.

Before the fix: `E + X` does not equal `T` (rows after midnight on that day are in neither run); `I` is 0 or tiny, `N` is close to `T`, and `G` includes rows from the chosen day itself.
After the fix: `E + X = T`; `I = E`; `N = X`; `G` counts only rows from the next day on; the `date` column runs are unchanged.

The recording shows the run-step row counts on the real scenario screen, before (on `main`) and after (on the branch), each step marked passed, failed or untested.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. A1 to A4 are the failing-first unit tests on the rendered WHERE (in `backend/ValuePulse.Backend.IntegrationTests`), A5 to A8 the UI journey on a local sample product, A9 the regression guard for nothing nearby.

## Metric
Scenarios on date-and-time columns where the rows in the run differ from the day filter as described: zero. For any day D on such a column, count(`= D`) + count(`!= D`) equals the unfiltered count.

## Out of scope
- Times with a time zone conversion; the day is read as written, as `=` already does.
- Changing `>=`, `<`, `<=`, `=` or `between`, or `date` columns.
- Day-only values written in other lengths or formats (still treated as an exact time, as today).
- Changes to the filter UI, `Describe()` text or validation messages.
- Parameterised queries.

## Risk
Touches `backend/ValuePulse.Backend/Services/DecisionIq/DecisionIqRowFilters.cs` plus a new test file. No auth, access policy, secrets, settings, migrations, CI or deletes. Merges on green gates. Note: the Databricks connection is unavailable for journeys (403, an environment problem), so the journey uses a local sample product; dialect differences (SQL Server `CAST(... AS DATETIME2)`, BigQuery `DATETIME`) are proven by the unit tests.

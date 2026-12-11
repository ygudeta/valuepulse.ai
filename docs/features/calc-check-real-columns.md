# Calculated-field check recognises the dataset's real columns

## User need
An analyst or business user adding a calculated field to a dashboard widget (typed by hand or suggested by the AI) needs the check to confirm a formula such as `AVG([dep_delay])` when `dep_delay` is a real column of the chosen dataset. Today the check says the column "isn't a field of this dataset", so every formula, including the ones the AI suggests, fails. Users lose trust in both the editor and the suggestions.

## Journey
1. Open a dashboard whose dataset has real columns (test boards: 30993888 with `dep_delay`, 2881680 with `delay_minutes`). The dashboard must be loaded the way the app normally loads it, so the dataset's columns come from the profiled-columns path.
2. In the widget editor, add a calculated field on that dataset and enter `AVG([dep_delay])`. This is `POST /bi/30993888/calculations/check` with `semantic` = the dataset's id and `formula` = `AVG([dep_delay])`.
3. Repeat on board 2881680 with `AVG([delay_minutes])`.
4. Ask the AI to suggest a calculated field, then run the check on the formula it returns.
5. Enter a formula that names a column that does not exist, e.g. `AVG([no_such_column])`.

Expected at the end:
- Steps 2 and 3 return `ok: true` with a real value, not "[x] isn't a field of this dataset" (today both return `ok:false`).
- Step 4: the suggested formula passes its own check.
- Step 5 still returns `ok: false` with the "isn't a field of this dataset" message.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1: `AVG([dep_delay])` on board 30993888 returns `ok: true`.
- A2: `AVG([delay_minutes])` on board 2881680 returns `ok: true`.
- A3: Column names match case-insensitively and ignoring punctuation, as before (`[DEP_DELAY]` and `[dep delay]` resolve to `dep_delay`).
- A4: A column that does not exist still returns `ok: false` with the "isn't a field of this dataset" error.
- A5: A semantic-layer dimension used in a formula still resolves.
- A6: A formula suggested by the AI for the dataset passes the check.
- A7: When the dataset's columns come only from the semantic view, the check still resolves them.
- A8: An automated test covers A1 (a table with columns only in `ColumnsWithProfiles` passes the check), and the existing backend tests in the touched projects still pass.
- A9: The calculation catalog (the sibling method that already falls back to semantic-view columns) returns the same column list as before.

## Metric
Share of `/calculations/check` calls on real columns that return `ok: true`, up from about 0 on rebuilt dashboards. Fewer "isn't a field of this dataset" errors on formulas the AI suggested.

## Out of scope
- Changing the formula language or the translation to SQL.
- Redesigning the calculated-field editor.
- Other tickets that might share this cause (e.g. F15). They are checked separately, not fixed here.

## Risk
Auth, access, secrets, settings, migrations, CI, deletes: none. If the fix fills the columns once for all consumers (in the session loading), other agents will see more columns. That is the intended data, but the builder should run the affected tests of those consumers.

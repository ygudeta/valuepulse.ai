# Negative money reads "-$1.2M", not "$-1.2M"

Ticket S12261. Same defect class as S12211 (board list headline, fixed in `frontend/src/modules/bi/headlineValue.ts`, which already writes `-$1.2M`). Four other places still put the `$` in front of an already-signed number.

## User need
A data leader or analyst reading a loss, a negative threshold or a negative objective must see the number written the normal way: sign first, then the currency symbol ("-$1.2M"). "$-1.2M" looks like a typo and makes people doubt the number.

## Journey (reproduces the bug)
Use a local sample product (e.g. the Formula 1 board /bi/2868822), owner signed in.
1. **Alerts.** Open the board, open the Deliveries/Alerts panel, add an alert on a KPI whose format is currency, with threshold `-1200000`. Before: the threshold, last value and current value read "$-1.2M". Expected: "-$1.2M".
2. **KPI calculation.** Open the KPI calculation editor, set format to currency, enter a formula that evaluates to a negative number (e.g. `0 - 1234.5`), run the check. Before: check value "$-1,234.5". Expected: "-$1,234.5".
3. **Board parameter.** On a board with a currency parameter, set the value to `-500`. Before: "$-500". Expected: "-$500".
4. **DecisionIQ.** Run (or open a finished) scenario whose optimized objective is a negative currency amount. Before: "$-211.6K" in the run list, the run header and the run summary. Expected: "-$211.6K".
5. **Nothing nearby broke.** Positive, zero and empty values in the same places read as before ("$1.2M", "$0", "—"), and percent and plain-number formats are unchanged.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1-A4: a unit test per formatter (alert `shown`, calc editor `shown`, DecisionIQ `money`, board parameter) with a negative and a positive value; written first, fails before the fix, passes after.
- A5-A8: on a local sample product, each of the four places reads with the sign before the symbol.
- A9: positive, zero, null and non-currency formats are unchanged.
- A10: the board list headline (S12211) still reads "-$1.2M".

## Approach
Reuse the sign-before-symbol rule that `headlineValue` already has (`${v < 0 ? "-" : ""}$${format(Math.abs(v))}`) instead of a fourth copy, keeping each place's own number format (compact, grouped, locale). Export the formatters needed for tests. No layout or wording change (keep the UI familiar).

## Metric
No "$-" pattern remains in rendered money in these four places; a repo search for `$${` followed by a signed value finds none left in the touched files.

## Out of scope
Other currencies or locale-specific symbol placement (everything stays "$" as today); other formatters not listed in the ticket; redesign of the alert, calc or DecisionIQ screens; backend changes.

## Risk
None of the owner-approval paths (no auth, access, secrets, settings, migrations, CI or deletes). Frontend display only. Fast-lane size, but the ticket asks for tests and a before/after recording.

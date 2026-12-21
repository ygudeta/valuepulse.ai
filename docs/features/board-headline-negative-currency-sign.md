# Board headline shows negative money as "-$1.2M"

Ticket S12211 · bug fix · severity low · area: Dashboards (BI)

## User need
Anyone scanning the Dashboards list reads each board card's headline number to see how the business is doing. When the headline is a loss, a negative net change or a budget overrun, the card shows "$-1.2M" or "$-340". The sign is in the wrong place and reads as a typo. Money should read "-$1.2M".

## Journey (reproduces the bug)
1. Sign in to the local app slot and open Dashboards (the boards list).
2. Find a board whose headline measure is a currency and negative. If none exists, on a local sample product (e.g. Formula 1 or Financial, not the Databricks-backed products) build a board with a negative currency measure (profit, net change) and save it.
3. Read the headline on the board card, and any extra numbers shown on the card.
Expected at the end: the card shows "-$1.2M" (sign, then symbol, then amount). Today it shows "$-1.2M".

Cause: `headlineValue()` in `frontend/src/modules/bi/BIBoardsList.tsx` builds the currency string as `$${compact(v)}`, and the number formatter puts the minus inside the amount. The same function feeds the headline (card) and the extra numbers on the card, so both are wrong.

## Fix shape
Format the absolute value and prefix the sign for currency: `${v < 0 ? "-" : ""}$${compact(Math.abs(v))}`. Move or export `headlineValue` (small helper file or named export) so it can be unit tested. Percent, percent100 and plain numbers keep their present output.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 Unit test: currency 1234567 gives "$1.2M"; it fails on main for the negative cases and passes after the fix.
- A2 Unit test: currency -1234567 gives "-$1.2M".
- A3 Unit test: currency -340 gives "-$340"; 340 gives "$340"; 0 gives "$0".
- A4 Unit test: null, undefined and NaN give "–" for every format.
- A5 Unit test: percent and percent100 outputs are unchanged, including negatives (percent -0.123 gives "-12.3%").
- A6 UI, Dashboards list: a board card whose headline is a negative currency shows "-$…" with the sign before the symbol; no "$-" appears anywhere on the card.
- A7 UI, Dashboards list: a board card with a positive currency headline still shows "$…" with no sign, and cards with percent or plain-number headlines look as before.
- A8 UI, Dashboards list: the extra numbers on a card (second call site) also show "-$…" for a negative currency.

## Evidence
Before and after recording of the board card on a local sample product with a negative currency headline (before shows "$-", after shows "-$"), each step marked passed, failed or untested.

## Metric
No "$-" strings in rendered board cards. Fewer reports of misread negative figures on the list.

## Out of scope
Currencies other than "$", locale-specific symbol placement, the board detail page and chart labels, headline colouring or change arrows, and redesign of the card.

## Risk
None. Frontend display only: no auth, access, secrets, settings, migrations, CI or deletes. Fast lane applies (under 20 lines, no risky paths).

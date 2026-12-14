# Traceable numbers

## User need
An analyst or business user reading a PulseIQ answer or a PulseBI dashboard needs to know where a number came from before they act on it or repeat it. Today the answer shows an "answer basis" footer, but the figures themselves carry no provenance. The user should be able to point at any figure and see its source, filters, definition and size, with no second question and no extra model call.

## Scope of "a number"
- PulseIQ: KPI tiles (`kpis` chunks), numbers in the summary text that come from the result, and measure cells in result tables.
- PulseBI: KPI/number widgets and measure cells in table widgets on a board.
- Dimension values, ids, dates and row indexes are not measures and get no popover.

## Journey
1. Open PulseIQ and ask: `@US Airline Operations 360 how many flights were cancelled in 2025?`
2. The answer shows a KPI tile with the cancelled-flights count.
3. Hover the number with the mouse (or Tab to it). A small popover opens.
4. The popover lists: source data product and table(s); filters applied (year 2025, cancelled = 1); the metric or calculation (the certified metric name and its certification state when one was used, otherwise the plain calculation, e.g. `COUNT(*)`); the row count behind the number; and links **View SQL** and **Lineage**.
5. Activate **View SQL**: the SQL that produced the number opens.
6. Press Escape: the popover closes and focus returns to the number.

Expected at the end: the user has seen the source table, the filters, the metric definition and the row count, and has opened the SQL from the popover.

## Design notes for the builder
- Provenance is built on the server from what the answer already holds (its SQL, tables, answer basis, glossary/KPI definitions). No extra model call. Add a compact `provenance` entry to the answer payload (per figure or per chunk, referenced by figure id) and extend `frontend/src/types/aichats.d.ts`.
- Reuse the existing `AnswerBasis`, SQL and lineage views for the two links; the popover only links to them.
- PulseBI widgets get the same fields from the widget's own query, its dataset and its filters (including board-level filters).
- Honesty rules: if a field is unknown (for example the row count could not be computed), show "Not available" for that field rather than guessing. Never show a certified state for a metric that is not certified. If a number cannot be traced at all, it gets no popover and is not styled as traceable. An answer that read an owner-only table has no popover at all, for any reader.
- Data minimisation: the popover shows table names, filter expressions and definitions the user already has access to. It must not reveal tables, columns or filter values the user's access policy hides, and must not include row-level data.
- Accessibility: the number is focusable (`tabindex=0`), has an accessible name that says it has source details, and exposes the popover through `aria-describedby`/`aria-expanded` with `role="dialog"` or `role="tooltip"` as appropriate. It opens on hover and on focus, is dismissed with Escape, stays open while the pointer is over it, stays inside the viewport on small screens, opens on tap on touch devices, and respects reduced motion. Popover text meets contrast requirements.
- Known risk: several numbers in one answer must not make the answer slower; provenance is computed once per answer, not per hover.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 to A4: the journey above for the cancelled-flights question.
- A5 to A6: certified metric and honest "unknown" behaviour.
- A7 to A9: summary text numbers and table measure cells.
- A10 to A11: PulseBI widgets.
- A12 to A14: keyboard, screen reader, small screens.
- A15 to A16: no second model call; access policy respected.
- A17: existing tests and build still pass.

## Metric
- Share of PulseIQ answers with at least one measure whose popover is available (target: above 90% of answers that run SQL).
- Popover opens per 100 answers (shows people use it), and View SQL / Lineage clicks from the popover.
- Fewer follow-up questions of the type "where does this number come from?".
- Latency of answers does not increase by more than 50 ms at the 95th percentile.

## Out of scope
- Tracing numbers inside generated documents, decks and PDFs (Work).
- Column-level lineage drawing; the Lineage link opens the existing lineage view.
- Editing metrics or filters from the popover.
- Changing the visual design of KPI tiles, tables or widgets beyond making numbers focusable.
- Numbers in free-text typed by the user.

## Risk
Touches the AI answer payload and frontend answer and PulseBI components. No auth, access policy, secrets, settings, migrations, CI or deletes are changed; it reads the existing access policy to decide what the popover may show. Because the popover can expose table and filter names, the reviewer should check the access-policy filtering (A16). Owner approval is not required by path.

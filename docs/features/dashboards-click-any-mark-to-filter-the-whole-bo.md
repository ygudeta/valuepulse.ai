# Dashboards: click any mark to filter the whole board

Ticket A4. Market notes: `.factory/intel-A4-market.md`. CUJs and screen grabs: `.factory/cuj/cuj.md`.

## User need
A business viewer on a board wants to click a bar, slice, point, table row or heatmap cell and see the rest of the board narrow to that value, then undo it just as easily. Today a chart click opens a page or a link, hover only highlights, and only map regions filter the board.

## Journey
1. Open a board built on a BIRD-based model (Postgres or MySQL) as a viewer.
2. Click a bar (category). Every other widget that has that column, or a column mapped to it in the same model, re-runs filtered. The clicked widget keeps all its data and dims the unselected marks.
3. A chip bar under the board title shows "Column: value" with an x on the chip and a "Clear all" button. The existing filter chips (including a map region pick) are listed in the same bar.
4. Ctrl/Cmd-click a second bar: the value is added to the same chip. Ctrl/Cmd-click a selected bar again: it is removed.
5. Widgets that cannot apply the filter (no such column in their model) stay as they were and show a short note "Not filtered by Column: value".
6. Click a table row or a heatmap cell: the same happens, using the row's or cell's dimension values (a heatmap cell sets both its dimensions).
7. Switch to another board page: the selection is still applied and shown. Export the board to PDF: the export has the filtered numbers and prints the selection in its header.
8. Remove one chip, or Clear all: the board returns to the unfiltered numbers.
9. Keyboard: Tab to a mark, Enter or Space selects, Ctrl/Cmd+Enter adds, Escape clears the selection made in that widget.
10. In board edit, each widget has a "When a mark is clicked" setting: Filter board (default), Go to page, Open link, Off. Widgets already saved with a page or link action keep that action and behaviour.

Expected at the end: a viewer can narrow a board from any mark, always sees why the numbers changed, and can undo it in one click.

## How this beats the market
1. Zero set-up: a click filters every widget sharing the column or a mapped column in the same model, with no per-widget wiring.
2. A chip bar on the board lists every selection with remove-one and Clear all, so the reason for a changed number is always visible.
3. A widget that cannot apply the filter says so, instead of silently not moving.
4. Selections are keyboard-operable, carry across board pages and are printed into the PDF export.
5. The board selection is one shared state that the PulseIQ agent can read and explain, and chips show whether a person or the agent set them (Stage 2 of this ticket only if the existing agent tool for board filters can be reused without new endpoints; otherwise follow-up).

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1 to A17). The agent-visible selection idea (beats-the-market item 5) is not in the acceptance list; it is a follow-up.

## Design notes
- Reuse the board filter pipeline (`applyBoardFilters` / `BIFilterBar` in `frontend/src/modules/bi/BIWidgetsFilter.tsx`, the same path the map region pick uses). The click adds values to a board filter on that column; no new backend endpoint is expected.
- Selection state lives in the board view's filter payload, so it persists across pages and is what the PDF export sends.
- Source widget: rendered from its unfiltered data; unselected marks dim (reduced opacity, with a non-colour cue such as an outline on selected marks).
- Marks need role=button, a focus ring, and an accessible name "Column: value, selected/not selected".
- Selection is never saved to the board; it is per viewer and per session (saved views are out of scope).

## Metric
Share of board views in which a viewer sets at least one mark selection (target: more than a third of board sessions with 2 or more widgets), and the share of selections cleared by chip or Clear all rather than a page reload.

## Out of scope
A cross-model column mapping editor (only the same model and columns already mapped), saved views, lasso or rectangle selection, changing existing chart designs.

## Risk
None expected: front-end change, plus the existing filter endpoint. No auth, settings, migrations, CI or deletes. If a widget setting needs a new field in the saved board JSON, it must be additive and optional (default "Filter board").

# Dashboards: targets, reference lines and conditional colour rules (A26)

## User need
A board author wants viewers to see "good or bad" at a glance: how a measure compares with its target, where the average
sits, and which cells are above, below or in range. Viewers include people who cannot rely on colour (colour blindness,
screen readers, black-and-white print), so every signal must also be an icon or text.

## What exists today (checked first; extend, do not duplicate)
- `display.goal` / `display.goalLabel`: one fixed-number target line (`frontend/src/types/bi.d.ts`, edited in `BIWidgetModify.tsx`).
- `display.better` ("higher" or "lower") and `display.compare`: the KPI comparison with the earlier period, drawn by `KpiCompare` (`KpiStates.tsx`, `$U.number.kpiChange`, tone good/bad/flat, `data-kpi-compare`). "Better when" is also used for diverging colour on bars and heatmaps.
- `display.analytics`: average, median, quartiles, min-max, trend, forecast, and `constant` / `constantLabel` / `constantParam` (a reference line at a number or board parameter).
- There is no conditional colour rule, no data bar, no colour scale in table cells, and no target taken from another measure.

So this feature adds only what is missing and reuses the three existing settings:
1. **Target** = the existing `goal`, extended so the target can also be another measure of the widget (e.g. "plan"). The KPI comparison "better when" direction decides what is good; it is not asked a second time.
2. **Reference line** = the existing `analytics` average, median and constant. Nothing new is stored; the editor shows them in the same "Targets and rules" panel next to the target.
3. **Colour rules** (new): a list of rules per widget, stored by meaning, not by chart type.

## Journey
1. Open a BIRD board (e.g. the Formula 1 board) as the owner, edit a bar chart widget, open the options.
2. In the "Targets and rules" panel set a target: a number, or pick another measure.
3. Add a reference line: average, median or a constant.
4. Add two colour rules: "below target" and "between 80% and 100% of target"; each shows a default icon and text label and can be recoloured from theme tokens.
5. Open a table widget on the same board: add a rule on a measure column, switch the column on to data bars, and another column to a colour scale.
6. Save. The board shows the target line, the reference line and the rule colours with icons and labels.
7. Switch to dark mode, open story view, export to PDF and PPTX: same signals appear.
8. Change the chart widget type (bar to line): rules that still make sense stay; others are dropped with a visible note.
9. Edit a rule, then remove it.
10. In the board assistant type "mark revenue below plan in red": a rule appears in the panel with a preview, a one-line explanation and Undo.

Expected at the end: the viewer sees good/bad without relying on colour, in every place the widget appears.

## Rules model (for the builder; stored in the widget display JSON, no database migration)
`display.rules[]`: `{ id, measure, op: above|below|between, value | from+to | targetRef, target?: "goal"|measure, tone: good|bad|warn|neutral, icon, label }`.
Column styles for tables: `display.cellStyle[measure] = "bars" | "scale"`. Tone is a theme token (never a raw hex), so light and dark both work.
A rule whose measure is missing after a type change is kept but marked "not shown for this chart type" and listed in the panel.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1 to A14).

## How this beats the market
1. **One "Targets and rules" panel** that extends the KPI comparison and goal settings already in the widget editor, so target, reference line and colour rules are set in one place and a "better when" is set once.
2. **Never colour alone**: every rule carries an icon and a text label by default, and the screen-reader label is generated from the rule ("Revenue 12% below plan").
3. **Theme tokens with contrast checks** for light and dark, and the same result on the board, in story view, in PDF and in PPTX.
4. **Rules by meaning, not chart type**: they carry over when the widget type changes, and drop only where they make no sense, with a note saying so.
5. **The board assistant sets them from a sentence** ("mark revenue below plan in red") as a normal, visible rule with preview, explanation, undo and removal.

## Metric
Share of boards with at least one target or rule after 30 days; share of rules that keep an icon or label (target: 100%); no increase in widget load time on boards with 20 widgets.

## Out of scope
Custom themes, small multiples, alerts when a target is crossed, rules on text columns, custom icon images.

## Risk
None: front end and widget display JSON only. No auth, access, settings or migration paths. If a backend field is needed to store the new display keys, it is a plain JSON property, not a schema change.

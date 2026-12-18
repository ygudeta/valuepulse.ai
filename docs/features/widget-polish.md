# Consistent KPI cards and chart styling in answers and dashboards (widget-polish, ticket D3)

## User need
Analysts and business users see the same number in a PulseIQ answer and on a PulseBI dashboard, but the card looks different in each: different padding, label and value sizes, number formatting, colours, and different empty and loading states. They should be able to trust that a pinned answer is the same card they saw in chat, in light and dark and on a phone.

## What is different today (from the code)
- PulseIQ answer KPI tiles (`ChunkKPIs`, `aichats.css` `[data-chunk-kpis]`): value at `text-2xl` condensed, padding `py-3 pr-3 pl-4`, 13% ash border, no uppercase label.
- AutoChart KPI tiles (`[data-chart-kpis]`, `AutoChart.tsx`): a third look, plain label and value.
- PulseBI KPI widget (`bi.css` `[data-widget-kpi]`): value 30px bold, uppercase 12px label with tracking, good/bad pill for the change.
- Empty and loading states are separate text and skeletons per surface (`data-chart-empty`, `data-skel-kpis`, `data-ghost-kpis`).

## Journey
1. Open PulseIQ and ask a question that returns a single value (for example "net revenue this month"). A KPI card appears in the answer.
2. Ask a question that returns a ranking or trend. A chart appears in the answer.
3. Choose "Add to dashboard" on the answer and open the PulseBI board. The widget shows the same card and chart.
4. Compare the two: padding, label size and case, value size, number format, change colours, axis and grid lines look the same.
5. Switch to dark mode, then to a 375 px wide window. Both still match and nothing overflows.
6. Trigger loading (slow query), empty (no rows) and error. Both surfaces show the same skeleton and the same wording.
Expected at the end: no visible difference between the answer card/chart and its dashboard copy, apart from dashboard-only controls.

## Approach (fix in place, familiar UI)
One token set, defined once as CSS variables and one TypeScript helper, read by both surfaces:
- Card: padding, radius, border, label size and case, value size and weight, change pill, goal bar.
- Numbers: one formatter (compact over 10,000, thousands separators, fixed percent and currency rules) used by chat tiles, AutoChart tiles, BI widgets and chart axes and tooltips.
- Colour: one chart palette, one good/bad/neutral pair, readable in light and dark.
- Axis and grid: axis label size, grid line colour and weight, legend position.
- States: one loading skeleton, one empty message, one error message with retry.
- Phone width (375 px): cards stack in one column, value never truncates, long labels wrap, axis labels thin out.
No layout redesign: card placement, controls and navigation stay as they are.

## Design
Exact decisions for the builder. Fix in place: placement, controls and navigation do not change. Define the tokens once in `frontend/src/styles/theme.css` (or a new `widgets.css` imported next to `bi.css`) as `--vp-kpi-*` / `--vp-chart-*` variables, and point `[data-chunk-kpis]` (aichats.css:139), `[data-chart-kpis]` (elements.css:1321) and `[data-widget-kpi]` (bi.css:558, 1033, 1206, 1625) at them. Use existing daisyUI colours (`--color-base-100`, `--color-base-content`, `--color-success`, `--color-error`, `--color-warning`) so light and dark follow the theme with no second set of values, except where a mix is stated.

### 1. KPI card tokens (one card, three renderers)
| Token | Value | Replaces |
|---|---|---|
| `--vp-kpi-bg` | `var(--color-base-100)` | chat `base-100/80` plus `ash/3` overlay; BI card fill |
| `--vp-kpi-border` | `1px solid color-mix(in oklab, var(--color-base-content) 13%, transparent)` | chat `border-ash/13`, AutoChart `border-base-300` |
| `--vp-kpi-radius` | `var(--radius-box)` (0.875rem, 14px) | chat `rounded-xl`, AutoChart `rounded-box` |
| `--vp-kpi-pad` | `16px` all sides; `12px` at 480px and below | chat `py-3 pr-3 pl-4`, AutoChart `p-4` |
| `--vp-kpi-gap` | `8px` between label, value, change; `16px` between cards; `12px` at 480px and below | mixed `gap-1/2/3/4` |
| `--vp-kpi-label-size` | `12px`, line-height 1.3, weight 500, sentence case, no uppercase, no tracking | BI uppercase 12px with tracking; chat 14px bold name |
| `--vp-kpi-label-color` | `color-mix(in oklab, var(--color-base-content) 74%, transparent)` | `opacity-70`, `/60` (60% fails 4.5:1) |
| `--vp-kpi-value-size` | `28px`, line-height 1.1, weight 600, `letter-spacing: -0.02em`, `font-stretch: normal`, `font-variant-numeric: tabular-nums`; `24px` at 480px and below | chat `text-2xl` ultra-condensed, BI 1.75rem condensed then 30px bold, AutoChart `text-2xl` |
| `--vp-kpi-value-color` | `var(--color-base-content)` | |
| `--vp-kpi-note-size` | `12px`, same colour as the label | chat `<small>` at 70% opacity |
| `--vp-kpi-min-width` | `160px`; cards wrap, never shrink below this | AutoChart `min-w-40` (same), chat `flex-1/4` |

Card layout, top to bottom: label, value row, change line, optional note, optional goal bar. The label comes first in every renderer (chat today puts the value above the name; flip it to match the dashboard).

Value row: value left, change on the same baseline to its right (`flex-wrap`, `align-items: baseline`, `gap: 4px 12px`). When the card is under 200px wide the change wraps to its own line, left aligned. The value never truncates and never wraps mid-number; a long label wraps to at most 2 lines, then ends with an ellipsis and carries the full text in `title`.

Symbol badge (chat only today): keep it, but make it `32px` (`size-8`) squircle with an `18px` icon (the current `symbol` icon, default `$A.icons.ui.trendingUp`), placed left of the label, not in the value row. A pinned widget shows the badge when the pinned chunk has a symbol; otherwise no badge, and the card still lines up because the badge sits in its own column.

### 2. Change indicator
- Glyphs: `▲` up, `▼` down, `▬` flat (as BI uses today). Chat's `$A.icons.ui.trendingUp` / `trendingDown` arrows in the value row go away; the glyph in the change line replaces them. The glyph and the sign are always printed, so meaning never relies on colour.
- Text: glyph, magnitude, period, e.g. `▲ 8.2% vs last 30 days`. Percent measures show `pts` (existing `KpiCompare` rule). Size 12px, weight 500.
- Colours: good = `var(--color-success)`, bad = `var(--color-error)`, flat = label colour. Text in light mode uses `color-mix(in oklab, var(--color-success) 65%, var(--color-base-content))` (and the same with `--color-error`) so it clears 4.5:1 on white; the glyph itself uses the plain token. In dark mode the plain tokens already clear 4.5:1 on `base-100`, so use them for both. "Good" follows `betterWhen`; chat's `sign: positive|negative` maps to good|bad.
- Shape: no pill, no background (the spec's "pill" wording means the coloured text run). Reuse the BI `data-kpi-compare` attribute in chat so both use one rule.

### 3. Goal bar (dashboard only, unchanged in shape)
`6px` high, `80px` wide, `rounded-full`, track `color-mix(in oklab, var(--color-base-content) 10%, transparent)`, fill `var(--color-warning)`, turning `var(--color-success)` when reached. Label 12px at the label colour. Chat cards do not show it.

### 4. Number formatting (one helper)
Create `$U.number.kpi(value, format)` in `frontend/src/core/utilities.ts` as a thin wrapper over the existing `$U.number.formatted` / `humanized`, and call it from `ResponseChunks.tsx` (chat tile), `AutoChart.tsx` (AutoChart tile), `BIWidgetsGrid.tsx` (BI tile, change line, goal) and the chart `valueLabel` and tooltip formatters. Rules:
- Under 10,000: thousands separators, at most 2 decimals, trailing zeros trimmed (`249.00` shows `249`, `1,234.5`).
- 10,000 and over: compact with at most 1 decimal, trailing `.0` trimmed (`12.4K`, `1.24M` becomes `1.2M`, `3B`). Suffixes `K`, `M`, `B`, `T`.
- Percent: 1 decimal always for values under 100 (`8.2%`), none at 100 or over; accepts 0–1 and 0–100 as `formatOf` does today.
- Currency: symbol first, no space (`$1.2M`), same compaction; negative is `-$1.2M`.
- Negative numbers use the true minus `−` (U+2212) in cards and axes, never a bracketed form.
- Missing value: `—` (em dash), never `NaN`, `null` or `0`.
- Full precision (unrounded, separators) goes in the tooltip and the screen-reader sentence.
- Locale separators follow the app locale; the compact suffixes stay as above.

### 5. Chart tokens (shared by AutoChart and PulseBI)
Axes and grid already come from `$U.chart.buildOption` and `$U.chart.ink()` (utilities.ts:570, 779), so they match in code; the work is to pin the values, remove per-surface overrides, and fix what differs in context. Pin these:
| Token | Light | Dark |
|---|---|---|
| `--vp-chart-axis-color` | `#465062` | `#c2c8d1` |
| `--vp-chart-legend-color` | `#262d3a` | `#e4e8ee` |
| `--vp-chart-label-color` (data labels) | `#343c4b` | `#d7dce4` |
| `--vp-chart-grid-color` | `rgba(140,150,170,0.16)` | same |
| Sizes | axis 12px, legend 12px (was 12.5), data label 11px | same |
- Grid: solid, 1px, horizontal lines only on vertical bar, line and area charts; vertical lines only on horizontal bar charts. No axis line, no ticks. Axis titles 12px in the axis colour.
- Palette: both surfaces default to the `pulse` palette from `$A.colors.palettes` (associatives.ts:300), which already passed the colour-blind validation in both modes; slot order is never reordered. A board's chosen palette and user-picked series colours keep winning on the dashboard (out of scope to change); a pinned widget copies the palette id of the chat chart. Limit 8 series; more become a grey "Other" (existing rule). Ranking bars are sorted descending, one axis, labelled units.
- Legend: bottom, centred, left-aligned at 480px and below, 12px, only when there are 2 or more series.
- Tooltip: the existing `$U.chart` hover card (heading, colour dot, name, value right-aligned in tabular figures). Both surfaces use it.
- Chart height: min `240px` in chat and on the dashboard widget; `280px` default in chat at 768px and above.
- Chart card chrome matches the KPI card: `--vp-kpi-bg`, `--vp-kpi-border`, `--vp-kpi-radius`, padding `--vp-kpi-pad`; chart title is the 12px label style above the plot, not larger.

### 6. States (same markup and words on both surfaces)
| State | Design |
|---|---|
| Loading, KPI | Skeleton card at `--vp-kpi-radius`, min-height `112px`: a `12px × 80px` label bar, a `28px × 120px` value bar, a `12px × 100px` change bar. Bars `rounded-md`, colour `color-mix(in oklab, var(--color-base-content) 8%, transparent)`, pulsing to 14% over 1.2s. Reuse `data-skel-card` from bi.css:1819; chat renders the same element. Set `aria-busy="true"` on the card. |
| Loading, chart | Skeleton card min-height `240px`, title bar then 6 bars of rising heights, same colours and pulse. |
| Empty | Centred 14px text at the label colour, max width `24rem`, current wording (`$L.l2543`, `$L.l2544`, `$L.l2587` for chat, reused on the dashboard instead of the per-widget text). KPI cards show the value `—` with the note "No data for this period" in place of the change line. No illustration. |
| Error | One line in `var(--color-error)` text mixed 65% with base-content in light (plain in dark), then a `btn btn-sm btn-ghost` "Try again" that re-runs the query. Same on both surfaces; the dashboard keeps its existing menu actions. |
| Reduced motion | `@media (prefers-reduced-motion: reduce)`: skeleton does not pulse (static 10%). |
| Hover / focus | Cards are not interactive by default; no hover style. If a card is a link or button, use the existing focus ring (`outline 2px var(--color-primary)`, offset 2px). Chart hover is the tooltip only. |

### 7. Light, dark and phone checks
- Light and dark: only theme variables and the two ink sets above change; no hard-coded colour in the new CSS except the ink hexes. Verify label, change text and axis text at 4.5:1 or better on `base-100` in both modes.
- Phone (375px, and 390px): cards in one column (`grid-template-columns: 1fr`) up to 480px, two columns from 480px, four from 1024px (matches `data-skel-kpis`). Padding 12px, value 24px. No horizontal scroll: set `min-width: 0` on card children. Long labels wrap to 2 lines. Chart axis labels use `hideOverlap` and `interval: "auto"` so they thin out rather than overlap, long category names truncate to 14 characters with the full name in the tooltip, legend moves below the plot, plot margins keep the y-axis labels inside the card.
- Chat bubble at 480px and below keeps its existing `p-4` wrapper; the cards inside do not add a second inset.

### 8. Accessibility
- Each KPI card gets `role="group"` and `aria-label="Net revenue $1.24M, up 8.2% versus last 30 days"` built from the label, full-precision value, direction word and period; the visual glyph is `aria-hidden`.
- Each chart gets a one-line text summary (chart type, measure, range, highest and lowest category) as visually hidden text next to the canvas.
- Target size 44px for any control added to a card.

### 9. Evidence to capture (builder)
Screens of one KPI card and one chart, in the PulseIQ answer and as the pinned PulseBI widget, at 1280px and 375px, in light and dark (8 pairs), plus loading, empty and error. Use clean demo data, not `factory-test` items. A token-diff test reads the computed styles of both renderers (padding, font sizes, border, radius, colours) and fails on any difference.

## How this beats the market
1. **One look from question to dashboard.** A PulseIQ answer and its pinned PulseBI widget read the same tokens, so the pinned copy matches what the user saw in chat in light, dark and phone width.
2. **Empty, loading and error are part of the design.** Same skeleton and same plain wording on both surfaces, not left to each chart.
3. **Colour-blind-safe by default.** Good/bad change colours always come with an arrow and sign, so meaning never relies on colour alone.
4. **Screen-reader text on every KPI card and chart.** Each card exposes one sentence ("Net revenue $1.24M, up 8.2% versus last month"); charts get a short text summary.
5. **Phone width is tested, not hoped for.** Card and chart layout at 375 px is checked in light and dark as part of the feature.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.

## Metric
Share of PulseIQ answers with a KPI card or chart that are pinned to a dashboard (expected to rise as the pinned copy matches), and fewer support or feedback notes about "looks different". Measured on demo data via a visual comparison test: zero token differences between the two surfaces.

## Out of scope
- New chart types, new dashboard layouts or a user-editable theme editor.
- Per-widget colour overrides already set by users (these keep winning, as today).
- WorkIQ document and slide charts, the Explorer, map charts.
- Backend or data changes.

## Risk
None of the owner-approval paths (no auth, access, secrets, settings, migrations, CI or deletes). Frontend styles and a number formatter only. Existing tests are not edited.

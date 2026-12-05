---
name: data-rich-work
description: Use when PulseIQ / Work (WorkIQ) makes or edits a document, deck, workbook or PDF that has a related data product (a 360 product or asset named with @, or found by the router). The file must analyse the product's data with KPI tiles, charts and a compact table built from real query results, not just mention it. Also use when changing the Work writer (WorkAgent.WriteAsync), WorkStyle rules, report visuals (WorkVisual, WorkFiles.Visuals.cs) or the document preview (WorkPreview.tsx docHtml).
---

# Data-rich Work files

When a request touches a company data product, the deck, report, workbook or PDF is a **data analysis**, not a text summary. People expect what PulseIQ's own answer shows (a chart of the trend with a "Based on" line), inside the file.

## The rule

1. **Query the product.** Deep research on the data product returns query results (`FormatTableDto` chunks). `SearchHub.Work` collects them with `TablesOf` as `WorkDataTable`s (`T1`, `T2`, …) and hands them to the writer for every kind of file (document, deck, workbook; PDF is the document).
2. **Analyse, then show.** The writer gets the tables plus `WorkStyle.DataAnalysis` and must produce:
   - **3–4 KPI tiles** near the start (`{"kind":"figures"}`): headline numbers computed from the tables (totals, shares, change, peaks).
   - **2–4 charts** where the text discusses them (`{"kind":"chart","chart":{"fromTable":"T1","x":"…","y":["…"]}}`): line or column for time, bar (largest first, top 10) for rankings, 2–3 series for comparisons. Never a chart of one number.
   - **1 compact table** (`{"kind":"table","fromTable":"T2","columns":[…],"top":12}`) of the rows that matter.
   - Every visual has a title that is a question answered ("Thrombosis rate by year, %") and a **"Based on:"** line: what was measured, from which records, which period.
3. **Numbers come from the data, not the model.** Charts and tables name a table and columns; the server fills the values (`WorkFiles.ResolveVisuals`, `FillChart`, `FillTable`). A visual whose table or columns don't match is dropped (a chart slide falls back to bullets). KPI tiles are the only typed numbers and must come from the tables or the notes.
4. **The text interprets.** Paragraphs say what each visual shows and why it matters; they don't repeat every number. Say what the data cannot show (small samples, missing years, old records) once, and keep company data apart from outside sources.
5. **Native everywhere.**
   - Word: KPI tiles as a shaded table, charts as native editable charts (`ChartXml` + embedded workbook, the same builder as PowerPoint), tables in the report table style.
   - PowerPoint: chart slides from tables (`fromTable`), stats slide for the KPIs.
   - Excel: data tabs from tables (`fromTable`), formulas, native charts (already the workbook path).
   - Preview and PDF: `visualHtml` in `WorkPreview.tsx` (tiles, `ChartView`, table, captions).

## Where it lives

| Piece | File |
|---|---|
| Rules given to the writer | `ValuePulse.Backend/Service/WorkStyle.cs` → `DataAnalysis` (keep in step with this skill) |
| Prompt: tables for all kinds, visuals schema | `Service/WorkAgent.cs` → `WriteAsync` |
| Models | `WorkVisual`, `WorkChart.FromTable/X/Y/Top`, `WorkSection.Visuals` |
| Filling from data, Word rendering | `Service/WorkFiles.Visuals.cs` |
| Shared chart XML (Word + PowerPoint) | `Service/WorkFiles.cs` → `ChartXml(c, dataId, size)` |
| Preview / PDF | `web-spa-client-prod/src/modules/home/WorkPreview.tsx` → `visualHtml`, styles in `styles/home.css` (`[data-doc-visual]`) |
| PulseBI board → deck (PPTX / PDF / PNG) | `Services/BoardDelivery/BoardDeck.cs` (`POST /bi/{id}/deck`, deterministic from the widgets' query results), `modules/bi/biExport.ts` + `WorkPreview.deckImages / deckPdf / deckFile` |

## Checklist when changing this

- A request naming a product (`@Thrombosis Prediction 360 … executive summary`) produces a document with tiles, at least two charts and a table, each with a "Based on" line, and the same visuals in the .docx (open it: charts are editable, "Edit data" works).
- No visual shows numbers that aren't in the product's query results.
- Decks get chart slides from the tables; workbooks keep their formulas.
- Run `dotnet build`, `npx tsc --noEmit -p .`, `npx vitest run`, and build one real document end to end.
- Test every format, not just Word, and on more than one engine. Local 360 products: Thrombosis Prediction, Formula 1, California Schools (PostgreSQL); Superhero, Student Club, Debit Card Specializing (MySQL). Airline 360 is Databricks.
- Inspect the saved file, not the log. In .pptx the chart parts live under `ppt/slides/charts/`; spreadsheet XML uses an `x:` prefix (`<x:row>`, `<x:f>`).

## Known failure modes (fixed, keep them fixed)

- The writer puts a chart on a `bullets` slide; only `chart` slides render one, so it vanished. `ResolveVisuals` now promotes any slide with a filled chart to `chart` (its bullets sit beside it).
- Workbook key figures name raw columns (`total_revenue`) while sheets show prettified ones ("Total revenue"); exact matching dropped every figure, so the Summary had no formulas. Matching is now loose (case and separators ignored), and a dropped figure is logged as `Work workbook: key figure …`.
- Dropped charts are logged as `Work visuals: chart … names table …` or `… asks T2 for x=… y=[…]`, so a missing chart shows its cause in `backend.log`.
- Equal-width table columns wrapped labels a syllable per line; columns are now sized by content.
- `workiq.css` has a page-wide `[data-side]` rule (WorkIQ's side panel). A chart slide with notes carries `data-side`, so once WorkIQ's styles were loaded the slide became a bordered column: notes under the chart, column bars with no height. `[data-chart-slide]` now sets `flex-direction: row`, no border and no background itself.
- A 24-point line labelled every point and every month, so labels ran together: values only up to 12 points, and every k-th category label on longer series.
- A chart put one measure on the x axis ("Avg PT by avg TAT2": one average plotted against another, with an unnamed bar). `FillChart` now drops a chart whose x column is a measure (avg/sum/count/rate/share/pct…) holding numbers, and rows without an x label; `WorkStyle.DataAnalysis` says the x axis is a category, period or level.
- "Thrombosis rate by diagnosis, % (%)": a title that already contains its unit gets no "(unit)" after it (slide label in `WorkFiles.cs`, `WorkPreview.tsx` chart slide).
- The deck said "75 patients" where the chat's ontology-traced answer said "up to 7 patients" (80 examinations). The writer now gets the chat's earlier traced answers (`SearchHub.TracedAnswersAsync`, same product) as authoritative notes, and `DataAnalysis` says to keep examinations and patients apart and never turn a record count into a people count. Answers from a *different* chat are not seen.
- Counts agree with their nouns in the chat card and intro ("1 cited source", "1 source").
- "Split that by thrombosis grade" traced Patient (no filter, all 1,238) → Special Examination and said "7 of 806 examinations" (80 exist: 57/18/5): most examinations have no patient record, so the join shrank the set silently. The planner now drops an unconditioned start step (`LeadStepsToDrop`), a join that leaves rows out is flagged `coverage` ("Partial", no "Share of all"), and `TracedAnswersAsync` passes each step's counted figures, filters, splits and coverage to the writer so the deck uses the same numbers and nouns.
- The deck said "75 of 763 examined patients" (distinct patient IDs on examinations) with no word that most of those IDs have no Patient record. `DataAnalysis` now says a people count taken from an id column on other records is a definition and must carry a one-line note (tile note, "Based on:" or a sentence), with the traced answer's coverage figures when given.

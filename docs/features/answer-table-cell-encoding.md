# Answer tables: warehouse values are plain text (security fix)

## User need
Anyone reading a PulseIQ or deep-research answer must see the data exactly as it is stored, and must never have a
stored value run as code in their browser. Today a warehouse value such as `<img src=x onerror=window.__xss=1>` or a
column alias such as `<b>bold</b>` is sent to the browser as markup and drawn with `m.trust`, so it executes
(stored XSS through data).

## Decision: where the fix lives
Cells and column/header names are **plain text end to end**. The fix is on the **frontend**: the answer table renders
`column` and `cell` as text nodes (no `m.trust` for data) at `ResponseChunks.tsx` (~291, 303, 304). The backend
(`AgentResponseMapper.FormatCell` ~466, used at ~307, 405, 871; `ChatResearchService.ReadableTable` ~655) keeps
sending raw text. **No server-side HTML encoding is added**, so nothing is encoded twice (no `&amp;lt;`).
Intentional formatting stays safe: numbers formatted by `FormatCell`, `TraceableNumber` wrapping, and any link the app
itself builds are rendered through components, not through trusted data strings.
Builder: before removing `m.trust`, confirm by reading the code that no producer intentionally puts HTML into table
cells; if one does, that producer must move to a structured cell (text plus link), not trusted HTML.

## Other surfaces to check (same rule: data is text)
- KPI value (`AgentResponseMapper` ~307) and any KPI card rendering of a warehouse value.
- Deep-research slides (`ResearchSlides.tsx` `m.trust` of `slide.figures`, `slide.answer`, `slide.lead`, `slide.html`,
  list items) and `ChatResearchService.ReadableTable`: where a table or value built from query results flows into
  those fields, it must be neutral text (the research service may build its own markup, but only from text that is
  escaped once, at the point the markup is built).
- WorkIQ answer tables.
- Exports: docx, xlsx, pdf, csv must contain the literal text (`<b>bold</b>`), never entities (`&lt;b&gt;`).

## Journey (reproduces the bug)
1. On a local app slot, create a `factory-test` table whose text column holds `<img src=x onerror=window.__xss=1>`
   and a numeric column aliased `<b>bold</b>`, and register it as a factory-test product.
2. Open PulseIQ, pick the product with `@factory-test`, ask "list all rows".
3. The answer table shows the literal text `<img src=x onerror=window.__xss=1>` in the cell and `<b>bold</b>` in the
   header (not bold, no image). `window.__xss` is `undefined`.
4. Export the answer (xlsx and csv, and docx/pdf where offered): the files show the same literal text.
5. Ask for the same data as a KPI card and in a deep-research answer: literal text, no execution.
Before the fix: step 3 shows a broken image / bold header and `window.__xss` is `1`. Delete the test data afterwards.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.

## Metric
Zero answer surfaces that render a warehouse value as markup; a regression test for each (backend, component, export).
Normal answers (numbers, dates, traceable numbers) look unchanged.

## Out of scope
Prose answers written by the model (markdown rendering of the assistant's own text), chat history HTML, sanitising
model output, any redesign of the table. Fixing other `m.trust` uses not fed by query results.

## Markup quoted in model prose
The model quotes warehouse values in its own text ("The value '<img src=x onerror=...>' starts with...", "regions
starting with \"<img\""). Answer text has always been rendered as HTML, and models and server widgets rely on a few
formatting tags (`<b>`, `<sup>`, lists, links, tables), so those still render. Every other `<` (disallowed or unknown
tags such as `<script>`, `<iframe>`, `<img src=x>`, unclosed tags such as `"<img"`, comments) is shown as text
(`literalMarkup` in `frontend/src/core/html.ts`), before markdown rendering (raw HTML in markdown) and for html chunks,
so the rest of the sentence is no longer swallowed. `safeHtml` still sanitises everything rendered. Applies to PulseIQ
answer chunks, thinking steps, the prompt bubble and the slides' "Asked" line, deep-research slides, WorkIQ Ask and
the WorkIQ page answer, ontology graph answers and glossary text.

## Risk
Security (XSS fix). No auth, access policy, secrets, settings, migrations, CI or deletes: none needing owner approval
beyond the security review. Tests are new files only.

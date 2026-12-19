# Import wiki spaces and work items from the tools teams already use

User flow and screen grabs: `.factory/cuj/cuj.md`, `.factory/diagrams/user-flow.png`.

## User need
A space owner or project admin moving a team to ValuePulse wants to bring over their existing wiki pages (a zip of HTML or Markdown files) and work items (a CSV) with a preview first, so switching does not mean retyping. Switching cost is what keeps teams on their old tools.

## Journey
**A: wiki space**
1. Open a space at `/workiq/wiki`. Owners (people who can edit the space) see Import in the space header; readers do not.
2. Upload a zip of HTML or Markdown files. Folders become nested pages.
3. Preview: page tree, counts, cleaned items, skipped files, unresolved links. Nothing exists yet.
4. Import. Progress shows pages done of total. A final report is kept.
5. Undo this import moves the pages it created to the trash.

**B: work items**
1. Open a project at `/workiq/work`. People who can administer the project see Import CSV.
2. Upload a CSV and map columns: title, description, type, status, priority, assignee (by email), due date, labels. Title is required.
3. Preview with a per-row dry-run report; download it.
4. Import with progress and a report; Undo moves the created items to the trash.

Expected at the end: pages or items in place with correct nesting, fields and links, a report of every cleaned or skipped value, and a working undo.

## Design
- Reuse: `WikiService` page creation (so permissions, indexing and versions behave as for hand-made pages), the work tracker's `CreateAsync` rules for types, statuses, priorities and assignees, and existing soft delete (`TrashedAt` on wiki pages, `DeletedAt` on work items) for undo.
- Two phases: `preview` parses and validates and stores a short-lived, tenant-scoped parsed plan (no pages or items); `commit` creates from that plan. The server re-checks permission at both steps; the commit uses the importing person's existing rights only. Nothing grants extra access; imported pages inherit the target space's access and items the project's.
- Zip safety (checked before and while reading, streaming, never trusting header sizes): limits on upload size, entry count, total uncompressed size and compression ratio; entry names with `..`, absolute paths, drive letters, backslash tricks or symlinks are skipped and reported; nested archives are not opened; only `.html`, `.htm`, `.md`, `.markdown` and image types (png, jpg, gif, webp) are read. Exact limits are set in code and shown to the user in the refusal message.
- HTML and Markdown: Markdown is converted to HTML, then everything goes through one allow-list sanitizer: headings, paragraphs, lists, tables, code blocks, links, images, blockquotes only. Scripts, style blocks, event-handler attributes, `javascript:` and `data:` URLs (other than images that were in the zip), iframes, forms and remote image or stylesheet loads are removed and counted in the report. Remote images become a plain link. Imported images in the zip are stored as page attachments with the existing media rules.
- Links between pages: relative links between imported files are rewritten to the new page locations; unresolved ones stay as text and are listed.
- CSV: parsed with a real CSV parser (quotes, commas and newlines in fields). A cell beginning with `=`, `+`, `-`, `@`, tab or carriage return is stored as plain text and never evaluated; the report row says so, and any exported report neutralises such cells too. Unknown type/status/priority fall back to the project's default and are reported. Assignee is matched by email to people in the company with access to the project; no match leaves it empty and is reported. Bad dates and over-long values are skipped per field and reported. Rows without a title are skipped.
- Undo: each import is a run record listing the ids it created. Undo moves only those pages (or items) to the trash, can be done by the person who ran it or a space owner / project admin, and items changed meanwhile are still trashed with the change kept in the trash.
- Progress: commit runs as a background job; the page polls run status (counts done, total, state) and survives a reload. Large imports are processed in batches.
- Runs are attributed (who started, person or agent), recorded in the audit trail, and an agent may prepare a preview but only a person with permission commits.
- Accessibility: steps are labelled, progress is a `progressbar` with live text, warnings use text plus icon (not colour alone), all controls are keyboard operable.
- New tables only (additive migration): `ImportRuns` (kind, target, state, counts, report json, who, when) and `ImportRunItems` (run, kind, created id).

## How this beats the market
1. A "what we clean" report on every upload (scripts, handlers, remote loads, blocked paths, ratio refusals) shown in the preview before anything is created.
2. One-click undo for a whole import, pages or work items, by moving what it created to the trash.
3. One dry-run report for CSV listing every skipped, unmatched or neutralised value per row, downloadable.
4. Links between imported pages are rewritten to the new pages and unresolved ones are listed, so the tree works on day one.
5. Imports are attributed runs: people and agents can prepare, only a person with existing rights commits, with progress and the report kept in the audit trail.

## Acceptance criteria
See `.factory/acceptance.json` (mirrors this list).

## Metric
Share of new spaces and projects started by an import; share of imports finished without undo; share of previews with warnings that proceed to import.

## Out of scope
Live connections to other tools or their APIs, importing comments, history, attachments other than images, permissions or users from the source, updating existing pages or items (imports only add), Word or PDF input, recurring imports.

## Risk
Database migration (additive: two new tables, checked by `tools/migration-check.py`). No auth, access-policy, settings or CI changes; endpoints reuse existing space-edit and project-admin checks. Untrusted file input is the main security surface: covered by hostile-zip and hostile-HTML fixtures asserted refused or cleaned.

## Test notes
Generated fixtures only, in the test projects: a good zip (nested folders, headings, tables, lists, code, images, cross links), a hostile zip (traversal entry, absolute path, oversize, many entries, high ratio, nested archive), hostile HTML (script, onclick, javascript: link, remote image, iframe, style), and CSVs (good, formula cells, unknown assignee, bad status, missing title). Slot harness: owner imports; `--session --as 13` (Bea, viewer) is refused; `--as 15` (Ana) is matched as assignee. Created things are named "factory-test ..." and deleted afterwards.

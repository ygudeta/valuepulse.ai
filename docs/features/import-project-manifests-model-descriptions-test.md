# Import project manifests: model descriptions, tests and lineage

## User need
An analytics engineer keeps descriptions, tests and lineage in a transformation project. They want that knowledge on the matching catalog tables without retyping it, and without losing what colleagues wrote by hand.

## Journey
Diagram and screen grabs: `.factory/cuj/cuj.md`.
1. On a connection's catalog, choose "Import project manifest" and pick a manifest JSON (and optionally run results JSON).
2. The app validates the files (size limit, strict parsing) and shows a preview: matched tables, unmatched items with reasons, what each table would gain, and fields kept because a person edited them. Nothing is written.
3. Choose Apply. Matched tables gain description, tags, column documentation, model lineage and last test status; each is marked with its origin (the import name and date).
4. Upload again: existing items update in place (no duplicates) and a list shows items no longer in the project.
5. Choose "Remove import": everything that import added goes; human edits stay.
Expected at the end: the catalog is as before the import, apart from human edits.

## Rules
- Matching: database, schema and name, using each platform's case rules (e.g. Postgres folds unquoted names to lower case; others keep or fold upper case). Case-only differences that the platform treats as the same match; ambiguous matches are reported as unmatched with a reason, never guessed.
- Never overwrite human edits: a field edited by a person is kept; the preview says so. A field with no human edit is imported.
- Origin: every imported field, tag, lineage edge and test badge shows it came from the named import; human and agent edits show their own origin.
- Safety: a size limit; strict JSON parsing (unknown shapes, depth and count limits); all text is stored and shown as data (escaped, never executed or followed as instructions). Rejected files store nothing.
- Imports are owned by the person who made them and need edit rights on the connection; removal is recorded in the audit trail.

## How this beats the market
1. Upload with a dry-run preview of matched and unmatched tables before anything is written.
2. Platform-correct name matching, and every unmatched item named with its reason instead of silently skipped.
3. Per-field protection of human edits, with a visible origin badge (import, person, AI agent) carrying the import name and date.
4. Safe re-import (update in place, "no longer in the project" list) and one-action clean removal of fields, lineage and test badges.
5. AI agents can read imported lineage and test status with its origin; an agent-proposed import needs a person's preview and approval; strict limits and all manifest text treated as data.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (tested with a small hand-written fixture manifest and run results matching local BIRD toxicology tables, local Postgres).

## Metric
Share of imported tables that keep their descriptions after a re-import and share of preview-listed unmatched items resolved on the next upload; support questions about overwritten text should be zero.

## Out of scope
Running the project; fetching manifests from code repositories; column-level lineage from SQL; scheduled imports.

## Risk
No auth, access policy, secrets, settings or CI paths. A new table for import records is additive (see migration-check) and adds no changes to existing tables. Removal deletes only that import's own records, not human edits.

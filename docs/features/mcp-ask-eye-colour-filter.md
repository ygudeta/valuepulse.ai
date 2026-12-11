# MCP ask filters "blue eyes" on eye colour only

## User need
A person asking the MCP `ask` tool "How many superheroes have blue eyes?" needs the same answer PulseIQ gives (234). Today `ask` returns 239 because the step SQL also matches skin colour and hair colour, and the reading text says "eye colour" only, so the answer and its explanation disagree.

## Journey
1. Send `POST /mcp` with `tools/call`, tool `ask`, arguments `{ "product_id": 490, "question": "How many superheroes have blue eyes?" }`.
2. Read the answer text, the superhero step SQL and the step's reading text ("matched on").
3. Ask the same question in PulseIQ (PerformSearch) on product 490 and compare the count.
4. Repeat with "hair" and "skin" versions of the question (blue hair, green skin) and with one question on a table that has a single link to the target (e.g. superheroes by publisher).

Expected at the end: the MCP answer is "234 superheroes have blue eyes", the superhero step SQL filters on `eye_colour_id` only (no `skin_colour_id` or `hair_colour_id` in the WHERE clause), the reading text names the columns the SQL used, and PulseIQ and MCP agree.

Cause (to verify in code): the investigation compiler joins a step to the previous one through every foreign-key pair between the two tables. `superhero` has `skin_colour_id`, `hair_colour_id` and `eye_colour_id`, all pointing at `colour.id`. With no declared join columns, all three pairs are ORed together. The link is also chosen with `FirstOrDefault`, ignoring the plan's `Via`. The reading text is built from the plan, not from the pairs that were compiled.
Files: `OntologyGraphExplorerService.Investigation.cs` (about lines 583-586, 1029-1048, 1784-1790) and `OntologyGraphExplorerService.cs` (about lines 2056-2105).

Intended fix direction (engineering may refine):
- When several pairs reference the same target column (role-playing foreign keys), keep only the pair that matches the link's verb or description, or the plan's `Via`, by matching the column name without `_id` (e.g. `HAS_EYE_COLOUR` to `eye_colour_id`).
- If none matches, add a plan error naming the candidate columns and asking for `via`, so the planner retry loop resolves it.
- In compile, pick the catalog link by `Via` first; when `Via` is empty and several links join the same two entities, report the same error instead of taking the first.
- Keep OR only when the plan sets an explicit "any" flag.
- Build the "matched on" text from the compiled pairs.
- Declare join columns on the superhero ontology edges (eye, hair, skin, publisher).

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 to A3: the reported bug is gone (count 234, eye-only SQL, reading text matches SQL).
- A4: MCP and PulseIQ agree.
- A5 to A6: hair and skin questions each filter on their own column only.
- A7: single-link joins are unchanged.
- A8: an ambiguous multi-column link without `via` yields a plan error, not a silent OR.
- A9: an explicit "any" plan still ORs.
- A10: regression test added and passing.
- A11: existing compile-path tests still pass (no benchmark run in this ticket).

## Metric
MCP `ask` and PulseIQ return the same count for role-playing colour questions on product 490. The share of investigation steps whose "matched on" text equals the compiled columns is 100%.

## Out of scope
- Redesigning the planner or the PulseIQ answer UI.
- Changing how PerformSearch answers.
- Other ontologies beyond declaring join columns on the superhero edges (airline "any" behaviour is only preserved through the explicit flag).

## Risk
No auth, access, secrets, settings, migrations, CI or deletes. Behavioural risk: airline questions that relied on the implicit OR (an airport through departs or arrives) now need `via` or the explicit "any" flag. Benchmark sets (ontology-sql-bench, WWI, Mini-Dev) are not run in this ticket; the owner may schedule them separately. All checks run on an app copy (warehouse data readable) in a few minutes. Owner approval not required by path rules.

# Object explorer: typed % and _ are searched as plain characters (S12221)

## User need
An analyst or business user exploring an object type types text into the search box or a "contains" / "starts with" filter and expects to find objects whose text contains exactly what they typed. Today `%` and `_` act as SQL LIKE wildcards, so the list shows the wrong objects and the user cannot trust the result.

## Bug (how to see it)
`LikeText` (OntologyGraphExplorerService.ObjectExplorer.cs:166) escapes quotes and backslashes only.
- Search `_` matches every object with any text.
- Search `50%` matches every value that starts with 50.
- Filter "name contains a_b" also matches `aXb`.
Same helper feeds: search box (ObjectExplorer.cs:180-181), "contains" and "starts with" filters (ObjectExplorer.cs:146-147), computed-rule filters (Computed.cs:87-88).

## Journey (reproduces the bug; use a local sample product, e.g. the Formula 1 board /bi/2868822, never a Databricks one)
1. Sign in, open the Formula 1 product and click Explore on an object type with text properties (e.g. drivers or circuits).
2. Type `_` in the search box.
3. Before the fix: the list shows (nearly) every object. After: only objects with a literal underscore in some text value, or none.
4. Type `50%`. Before: everything starting with 50. After: only objects containing the literal text `50%`, or none.
5. Add filter "<text property> contains a_b" (or any value with `_`). After: `aXb`-style values are not returned.
6. Regression: search for a normal word (e.g. a driver surname) and use "starts with" on a plain value: the same objects as before are returned; a term with an apostrophe or backslash still works and does not error.

## Fix direction (smallest)
One helper returns the LIKE pattern text with `\`, `%` and `_` escaped using an escape character, plus the ESCAPE clause where the dialect needs it. Used at all five call sites. Existing quote and backslash literal escaping is kept. Dialect notes: BigQuery has no ESCAPE clause (backslash escape inside the pattern); the others accept `ESCAPE '!'` or equivalent. The builder confirms each dialect's behaviour in the unit test.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.

## Metric
Searches containing `%` or `_` return only objects that literally contain the typed text (zero false matches in the integration test).

## Out of scope
Changing search semantics (case folding, which columns are searched), regex or wildcard search as a feature, UI redesign, other LIKE users outside the object explorer.

## Risk
None of the owner-approval paths (no auth, settings, migrations, CI, deletes). Touches Service/OntologyGraphExplorerService.ObjectExplorer.cs and .Computed.cs and adds tests.

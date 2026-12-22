# Object explorer date facet: no phantom bucket when all objects share one day

Ticket S12222 (bug fix, low severity). Market research: not applicable to a bug fix; no intel file was needed.

## User need
An analyst or business user narrows the object explorer list until every remaining object has the same date, then opens the date facet to see the distribution. They expect one bar for that day. Today they also see a second bar with a backwards label ("D+1 to D") that is always empty, which makes the number look untrustworthy.

## Cause (for the builder)
In `FacetAsync` (`OntologyGraphExplorerService.ObjectExplorer.cs`, date branch, about line 448) `days = Math.Max(1, (hi - lo).TotalDays)`. When the smallest and largest date are the same day, `days` is forced to 1, so there are 2 buckets. Bucket 1 starts at D+1 and ends at D (inverted label, empty SQL range). Fix: use `Math.Max(0, ...)` so one bucket "D to D" is produced, and move the edge calculation into a small internal static method so it can be unit tested. The rest of the maths is already correct.

## Journey (reproduces the bug)
1. Open a local sample product that has a date column (for example the Formula 1 board, product 2868822, or another local sample product with a date property) and go to the object explorer for an object type with that date property.
2. Open the facet for the date property. Note the normal multi-bucket histogram.
3. Add a filter `date = <one day that exists in the data>` so every remaining object has the same date.
4. Open (or reopen) the date facet.
Expected at the end: exactly one bar labelled "D to D" holding the full count of the filtered list. Before the fix: a second bar labelled "D+1 to D" with count 0 is also shown.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 Single-day facet shows exactly one bucket, labelled "D to D", with a count equal to the number of filtered objects (explorer UI).
- A2 No bucket in any date facet has a start later than its end (explorer UI).
- A3 Unit test: lo == hi yields exactly one edge with From == To, and the test fails on the old code.
- A4 Unit test: two-day, 8-day and 30-day spans produce the same edges as before the change.
- A5 Unfiltered date facet on the same property still shows the usual multi-bucket histogram with the same counts as before, and the sum of bucket counts plus blanks equals the total.
- A6 Number facets are unchanged (explorer UI).
- A7 Before and after recordings of the facet on the filtered list, each naming its commit.

## Metric
No date histogram bucket has From later than To; single-day filtered lists show one bar.

## Out of scope
- Redesigning the facet or its labels.
- Number facet logic, other facet kinds, time-of-day bucketing.
- Any other change to the explorer filters.

## Risk
None: no auth, access, secrets, settings, migrations, CI or deletes. Backend service plus a new unit test only.

# Audit log search: `%` and `_` are searched literally

## User need
An admin (roles or company administrator) investigating the audit log types a term such as `_`, `%`, `a_b` or `100%` in the search box and expects only events that contain exactly that text. Today `%` and `_` act as wildcards, so the list is not narrowed, and a CSV export made with the same term contains events that do not match. For an audit trail this is a trust problem: a search that quietly shows unrelated events cannot be relied on as evidence.

## Journey (reproduces the bug)
1. Sign in as the owner (has roles and company admin scopes). Open Access management → Audit log.
2. Type `_` in the search box. Before the fix: nearly every row stays (an underscore matches any single character). After: only rows whose action, resource id, detail or IP contain a real underscore.
3. Clear the box and type `%`. Before: all rows. After: only rows containing a real percent sign (possibly none, then the list shows the empty state).
4. Type `a_b`: rows containing `axb` must no longer appear. Type `50%`: rows containing `50x` must no longer appear.
5. With a term still in the box, use Export CSV. The file contains exactly the rows the list shows.
6. Type an ordinary term (e.g. `login`, a product name, part of an IP such as `10.0`): results are the same as before, still case-insensitive and still a "contains" match. A term containing a backslash (e.g. `a\b`) matches the literal backslash.
Expected at the end: the search matches the typed text literally, in the list, the count and the CSV.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 `GET audit/log?q=a_b` returns only events whose detail contains `a_b`, not `axb`.
- A2 `q=50%25` returns only events containing `50%`, not `50x`.
- A3 `q=_` and `q=%` return only events containing a literal `_` / `%` in action, resource id, detail or IP.
- A4 The CSV endpoint with the same `q` returns exactly the matching events.
- A5 Search stays case-insensitive and a contains-match; plain terms behave as before; a backslash in the term matches a literal backslash.
- A6 Other filters (actor, channel, outcome, dates, person) combined with `q` still work; paging and count agree with the narrowed list.
- A7 UI: typing `_` in the audit log search shows only rows with an underscore (before: many unrelated rows).

## Metric
Searches containing `%` or `_` return only rows that contain those characters (zero unrelated rows); no change to the result of searches without them.

## Out of scope
- Other search boxes (the explorer was fixed in S12221).
- The `Action` prefix filter (`StartsWith`; EF already escapes it).
- Full-text, regex or wildcard search syntax; any UI change.

## Risk
Touches `AuditLogController.cs` (the audit log is an access/security surface, but the change only narrows read-only search results and does not change permissions or write data). No migrations, settings, CI or secrets. Owner approval is likely not required by `risk.sh`; the reviewer should confirm.

## Design note for the builder
Escape `\`, `%` and `_` in the trimmed term, build `%{escaped}%`, and use the three-argument `EF.Functions.ILike(col, like, "\\")` for all four columns. The S12221 helper is raw SQL for the explorer and is not reusable here; a small private static helper in this controller is enough (or a shared one if another EF caller will use it). Failing integration tests first in `backend/ValuePulse.Backend.IntegrationTests`: seed events with detail `a_b`, `axb`, `50%`, `50x`, then call the list and CSV endpoints.

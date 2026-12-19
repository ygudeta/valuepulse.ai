# Catalog trust signals: popularity and deprecation with a replacement

## User need
An analyst looking for the right table needs to see at a glance which assets are certified, which are much used, and which are deprecated and what to use instead. A steward needs to retire an asset safely, seeing what still depends on it.

## Journey
1. Analyst searches in Explorer (or the catalog search). Results show a Certified badge, a Deprecated badge with reason, date and a "Use this instead" link, and 30-day usage as counts: queries, boards, people. Certified and much-used assets rank first; deprecated last.
2. Analyst opens an asset page: same badges, usage counts and, if deprecated, a banner with the replacement link.
3. In Explorer and PulseIQ autocomplete (typing @), certified and much-used assets come first; deprecated ones are marked and warn when picked.
4. Asking PulseIQ about a deprecated asset returns a warning (reason, replacement) and suggests the replacement.
5. Steward (existing certify right, `productCertify`) opens an asset, chooses Deprecate, enters a required reason, a retire date and a replacement, and sees what still uses it (counts; board names only where the viewer may open the board). Confirms.
6. Steward can Restore, which undoes the deprecation. A user without certify rights (--as 13) has no Deprecate or Restore action and the API refuses.
Expected at the end: the asset is marked deprecated everywhere, and nobody is pushed to it silently.

## Data and privacy
- Usage is computed from the existing query log (QueryLoggerService) and lineage usage (LineageUsageController), last 30 days, as counts only.
- No person's name appears in usage. "People" is a count. Board or query names appear only if the viewer can already see them.
- Reason, date and replacement are visible to everyone who can see the asset.

## How this beats the market
1. One-step deprecation with required reason, date and clickable "Use this instead", visible in search, asset page, autocomplete and chat.
2. 30-day usage as plain counts from the existing query log and lineage, with no names beyond what the viewer already may see.
3. Ranking by certification and real usage in Explorer and PulseIQ, with inline warnings and the replacement suggested at the moment of choosing.
4. The steward sees what still uses the asset on the same screen as the Deprecate action, before confirming.
5. Only people who already hold certify rights can deprecate or undo; PulseIQ gives the same status, reason, replacement and usage answer as the screens.
(Scout notes: .factory/intel-A20-market.md, local only. Some competitor facts there are from search summaries and unverified.)

## Acceptance criteria
Mirrors `.factory/acceptance.json`. CUJs and mockups: `.factory/cuj/cuj.md`.

## Metric
Share of Explorer and PulseIQ queries that target a certified, non-deprecated asset (up); queries against deprecated assets 30 days after deprecation (down).

## Out of scope
Ratings, comments, new roles, email notifications, automatic deprecation, propagation of deprecation through lineage.

## Risk
None expected: reuses the existing certify permission. If storing deprecation needs a database migration, it must be purely additive (new nullable fields in the existing certification JSON need none); any other migration needs the owner (handbook rule 7).
Open design note for engineering: prefer storing deprecation in the existing certification JSON to avoid a migration.

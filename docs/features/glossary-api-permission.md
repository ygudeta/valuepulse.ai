# Product glossary API enforces the glossary read permission

## User need
Product owners and data stewards decide who may see a product's glossary (General access, Restricted, grants). Today the screen hides the Glossary tab and search hides glossary hits for people without `productGlossaryRead`, but anyone in the company can call `GET /products/{id}/glossary` directly and read the text. The API must apply the same rule as the screen.

## Journey (reproduces the bug)
Market research: `.factory/intel-S1-market.md` was not provided; this is a defect fix, so no market comparison is made.

1. On a local slot, use a product (e.g. the Formula 1 product) whose access rules do not include `productGlossaryRead` for Bea Business (`--as 13`) but do for the owner.
2. As Bea (`--as 13`), open the product page: the Glossary tab is not shown.
3. As Bea, call `GET /products/{id}/glossary` directly. **Before the fix:** 200 with the glossary text. **After the fix:** 403, no glossary text in the body.
4. As the owner (permitted), open the Glossary tab and call the same endpoint: 200 with text, as before.
5. As Bea, call `POST /products/{id}/glossary/suggestion` on a product with a held-back suggestion: 403 (it returns the glossary in its response).
6. Grant Bea `productGlossaryRead` on that product: the same GET now returns 200 (access follows the product's own rules, not a role name).

Expected at the end: the API gives the glossary only to people the product's access rules allow, with the same 403 shape other product endpoints use (`StatusCode(403, { message })`, see `GetProductInsights`).

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- `GetGlossary` calls `_resourceAccess.HasProductPermissionAsync(id, "productGlossaryRead", User)` after the company check; a missing product in another company is still 404.
- `GlossarySuggestion` requires `productGlossaryRead` too (it returns the glossary content). Its existing behaviour for permitted users is unchanged.
- `CertifyGlossary`, `UpdateGlossary` and `GenerateGlossary` keep their existing checks. They also return the glossary body: the builder checks whether a non-reader can reach that body through them; if so, adds the read check as a floor before their existing logic and logs a Ruling. Existing write permissions are not loosened or reworded.
- Tests are new files only (backend/ValuePulse.Backend.IntegrationTests).

## Metric
No direct glossary reads by callers without `productGlossaryRead` (403 count on the endpoint goes up from zero only for callers the UI already hides the tab from); no 403 for permitted users.

## Out of scope
- Changing which roles hold `productGlossaryRead` or the permission model.
- UI changes (the tab is already hidden correctly).
- Glossary content that appears in search (already governed by `InternalSearchService.GovernedKey`).
- Changing existing tests, migrations or settings.

## Risk
Touches access policy enforcement in `ProductsController`: **owner approval required** (rule 7). No migrations, secrets, CI or deletes.

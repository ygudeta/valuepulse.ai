# Integration tests compile again

## User need
Developers and the factory's verify step rely on `backend/ValuePulse.Backend.IntegrationTests` (about 210 tests) to catch regressions in the API. The project no longer compiles on `main`, so none of those tests run and regressions go unnoticed. The test code must be brought up to date with the current production constructors.

## Journey
Reproduces the bug, then shows it gone.
1. From the repo root run `dotnet build backend/ValuePulse.Backend.IntegrationTests`.
   Before the fix: build fails with errors in
   - `AiUsageLoggerTests.cs` (lines 15, 59, 99): `AppDbContext` cannot be converted to the type the `AiUsageLogger` constructor now takes.
   - `AiModelSelectionResolverTests.cs` (line 164): missing required parameter `runtimeOptions`.
   - `AiModelCatalogServiceTests.cs` (line 379): missing required parameter `cache`.
2. Update those tests to the current constructors, using simple fakes, in-memory options or a `MemoryCache`. No assertion is weakened or deleted; no production code changes.
3. Run `dotnet build` again, then `dotnet test backend/ValuePulse.Backend.IntegrationTests`.
4. Open `https://localhost:<slot web>/` (terminal journey, `journey.mjs`) and confirm the app still loads.
Expected at the end: the project builds with 0 errors, the whole suite runs, and pass/fail counts are reported honestly in `.factory/build.json` notes. Any test that still fails is listed with its reason; unrelated failures are not fixed in this ticket.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.
- A1 build has 0 errors.
- A2 the three named errors are gone.
- A3 the whole project runs under `dotnet test` and the summary is recorded.
- A4 no existing assertion is removed or weakened, and no test is deleted.
- A5 no production code changed.
- A6 the Agents test project and backend build are not broken.
- A7 the app still loads in the recorded journey.
- A8 remaining failures, if any, are listed with causes.

## Metric
`dotnet test` on the integration project reports a total of roughly 210 tests discovered (versus 0 before), with the pass/fail split stated.

## Out of scope
- Fixing tests that fail for reasons other than compilation.
- Changing production classes, constructors or signatures.
- Editing CI workflows, migrations or settings.
- Adding new features or new tests beyond what constructor updates need.

## Risk
Test-only change under `backend/ValuePulse.Backend.IntegrationTests`. Touches none of: auth, access, secrets, settings, migrations, CI, deletes. No owner approval needed by path. Note: rule 3 forbids editing existing tests; this ticket is the explicit exception limited to constructor call sites, so the builder must record a Ruling in the ledger saying so.

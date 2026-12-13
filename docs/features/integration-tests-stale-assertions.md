# Integration tests: stale assertions

## User need
Engineers rely on the backend integration test suite as a trustworthy signal. Four tests fail because they assert old values, not because the product is wrong. A red suite hides real regressions, so each expectation must match current, intended behaviour.

## Journey (reproduces the bug)
1. From `backend/`, run `dotnet test ValuePulse.Backend.IntegrationTests --filter "FullyQualifiedName~AiModelCatalogServiceTests|FullyQualifiedName~TokenReplacementHelperTests"`.
2. Observe the failures below. For each one, production behaviour was read in code and judged intended (findings):
   - `AiModelCatalogServiceTests.GetAllModelsAsync_ReturnsFullUsCatalogWithApproximatedImages` expects 444 models. `Data/ai-models-us-catalog.json` now holds 525 model entries. Intended: the catalog grew (new providers and models).
   - `AiModelCatalogServiceTests.GetProvidersAsync_ReturnsOnlySupportedProviders` expects 9 providers. `AiLocalModelCatalog.SupportedProviderIds` now lists 14 (adds Fireworks AI, Baseten, Databricks, Ollama, LM Studio). Intended: the test already compares ids against `SupportedProviderIdsList`; only the hard-coded count is stale.
   - `AiModelCatalogServiceTests` component tests (`ComponentSelections_SupportCreateUpdateAndDeleteRoutes`, and any other test reading the system-wide entry via `GetComponentsAsync`) expect the system-wide component to have null Provider and Model. `AiModelCatalogService.GetComponentsAsync` now resolves it to the platform default (`AiDefaultProviderOptions`: provider `wfrdzzmkiy`, model `gpt-4.1-mini`) and names it "Company default". Intended: the UI shows the model that will actually be used. The static `AiComponentCatalog.CreateSystemWideComponent(null)` still returns null and keeps its own test.
   - `TokenReplacementHelperTests.HydrateTokens_ActiveOnly_WithFilter_ReplacesWith1` expects the output to contain `1 OR TRUE`. For template `({{THREAT_ACTIVE}} = 0 OR TRUE)` with a THREAT filter, the helper outputs `(1 = 0 OR TRUE)`. The `1` replacement is correct (filter active); the expected substring was wrong because the template keeps `= 0`. Intended per `TokenReplacementHelper.HydrateTokens`.
3. Expected at the end: the same command passes with corrected expectations and no assertion weakened.

If, while updating, any of the above turns out to be a real defect (for example duplicate model ids, or a provider listed without models), the builder reports a bug and does not change the assertion.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.

## Metric
The integration test project reports zero failures in the two touched test classes, and the number of assertions in them does not go down.

## Out of scope
- No production code changes.
- No edits to other tests, CI, migrations or settings.
- No change to the model catalog data or provider list.

## Risk
None. Test-only change.

# ValuePulse Web Client - Test Strategy

Three layers cover core logic, UI mounting, and real browser flows.

## Commands

| Command                    | Purpose                                         |
| -------------------------- | ----------------------------------------------- |
| `npm test`                 | Unit + component + integration (Vitest)         |
| `npm run test:watch`       | Vitest watch mode                               |
| `npm run test:coverage`    | Vitest with v8 coverage report                  |
| `npm run test:e2e`         | Playwright E2E (starts dev server on port 7771) |
| `npm run test:e2e:install` | Download Playwright Chromium (one-time)         |
| `npm run test:e2e:ui`      | Playwright UI mode                              |
| `npm run test:all`         | Vitest then Playwright                          |

## Layer 1 - Unit (`tests/unit/`)

Pure logic with minimal DOM: utilities, associatives, SQL tree helpers, workers, BI widget tools.

- Uses proto fixtures via `tests/fixtures/protoLoader.ts` where needed.
- Monaco / SignalR / workers are mocked in `tests/setup.ts`.

## Layer 2 - Component & integration (`tests/component/`, `tests/integration/`)

Mithril components rendered in **happy-dom**:

- **`tests/component/pages/all-routes.test.ts`** - every route from `src/core/app.ts` (20 routes).
- **`tests/component/elements/common.test.ts`** - shared elements with real `$U.http.collection()` state.
- **`tests/integration/auth-flow.test.ts`** - logged-in session + proto HTTP.

Helpers:

- `tests/helpers/mockAuth.ts` - session / route context
- `tests/helpers/mockHttp.ts` - `m.request` → `/proto/data/*.json`
- `tests/helpers/render.ts` - mount / teardown Mithril trees
- `tests/fixtures/appRoutes.ts` - route registry mirror

## Layer 3 - E2E (`tests/e2e/`)

Playwright against `https://localhost:7771` (see `playwright.config.ts`):

- `smoke.spec.ts` - app boot, auth page, debug globals
- `navigation.spec.ts`, `auth.spec.ts`, `products.spec.ts`, `bi.spec.ts`

Requires a browser:

```bash
npx playwright install chromium
# or use system Chrome/Edge:
# PW_CHANNEL=chrome npm run test:e2e   (Windows: set PW_CHANNEL=chrome)
```

## Coverage targets (`vitest.config.ts`)

- Overall lines/statements: **32%**
- `utilities.ts`: **58%** lines
- `associatives.ts`: **70%** lines
- `BIWidgetTools.ts`: **35%** lines

Current suite: **283** Vitest tests, **29** Playwright E2E tests (**312** total), **~33%** overall coverage.

### New component coverage (Vitest)

| File                                              | Focus                                               |
| ------------------------------------------------- | --------------------------------------------------- |
| `tests/component/elements/forms-and-ui.test.ts`   | Form controls, dialogs, list chrome, empty states   |
| `tests/component/modules/profiles.test.ts`        | Entity profile rows (product, user, job, BI, BO, …) |
| `tests/component/modules/details-options.test.ts` | Detail panels, options menus, system dialogs        |
| `tests/component/modules/records-widgets.test.ts` | Record dialog shells, ThoughtBox, ConversationList  |
| `tests/unit/core/utilities-more.test.ts`          | Routes filter, text/number/date/object helpers      |
| `tests/fixtures/entities.ts`                      | Proto entity loaders shared across component tests  |

## Notes

- JSX `<>` fragments are deliberate in views (Mithril `m.Fragment`). Vitest uses the same `oxc.jsx` pragma as Vite (`vitest.config.ts`), so fragments render correctly in happy-dom tests.
- Route tests use proto JSON under `public/proto/data/`; extend `mockResponseForUrl` aliases when adding new API paths.

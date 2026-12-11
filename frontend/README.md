# ValuePulse Web Client

Single-page application for [valuepulse.ai](https://valuepulse.ai) - PulseIQ, WorkIQ, CollabIQ, PulseBI, Products, Explorer, DecisionIQ and Access & governance.

**Stack:** Mithril · TypeScript · Vite · Tailwind CSS 4 · DaisyUI · ECharts · Monaco · SignalR

---

## Quick start

```bash
npm install
npm run dev          # https://localhost:7771 (self-signed SSL)
```

Open `https://localhost:7771`. Accept the local certificate warning (Vite basic-ssl).

| Step             | Command                                      |
| ---------------- | -------------------------------------------- |
| Production build | `npm run build`                              |
| Preview build    | `npm run preview` → `https://localhost:3331` |
| Type-check       | `npx tsc --noEmit`                           |
| All tests        | `npm run test:all`                           |

---

## Environment

Configure in `.env` (defaults shown):

| Variable            | Default   | Purpose                           |
| ------------------- | --------- | --------------------------------- |
| `VITE_SERVER_HOST`  | `0.0.0.0` | Dev server bind address           |
| `VITE_SERVER_PORT`  | `7771`    | Dev server port (also Playwright) |
| `VITE_PREVIEW_PORT` | `3331`    | Preview server port               |

---

## Scripts

### Development

| Command           | Description                              |
| ----------------- | ---------------------------------------- |
| `npm run dev`     | Vite dev server with HMR                 |
| `npm run build`   | `tsc` + Vite production bundle → `dist/` |
| `npm run preview` | Serve `dist/` locally                    |
| `npm run lines`   | Line-count helper (`src/core/lines.js`)  |

### Testing

| Command                    | Description                                                   |
| -------------------------- | ------------------------------------------------------------- |
| `npm test`                 | Vitest - unit, component, integration (~283 tests, happy-dom) |
| `npm run test:watch`       | Vitest watch mode                                             |
| `npm run test:coverage`    | Vitest + coverage report in `coverage/`                       |
| `npm run test:e2e`         | Playwright E2E (~29 tests, real Chromium)                     |
| `npm run test:e2e:install` | One-time Playwright browser install                           |
| `npm run test:e2e:ui`      | Playwright interactive UI                                     |
| `npm run test:all`         | Vitest then Playwright                                        |
| `npx tsc --noEmit`         | TypeScript check (app + tests)                                |

Details: [`tests/README.md`](tests/README.md)

### Deploy (requires SSH access to target server)

| Command                     | Target         |
| --------------------------- | -------------- |
| `npm run deploy:proto`      | Prototype host |
| `npm run deploy:staging`    | Staging        |
| `npm run deploy:production` | Production     |

Each runs: `build` → zip `dist/` → `scp` → remote unzip.

---

## Project layout

```
src/
  core/           app bootstrap, routes, utilities, values, locales, SQL
  elements/       shared UI (forms, lists, dialogs, charts, …)
  modules/        feature pages (products, bi, explorer, aichats, …)
  styles/         Tailwind / feature CSS
  types/          global TypeScript declarations (VPType*)
public/
  proto/data/     JSON fixtures (prototype API responses)
tests/
  unit/           pure logic
  component/      Mithril mount tests
  integration/    auth, routes, HTTP flows
  e2e/            Playwright browser tests
  fixtures/       route mirrors, proto loaders, entity helpers
  helpers/        mockAuth, mockHttp, render
```

### Path aliases

| Alias         | Path             |
| ------------- | ---------------- |
| `@core/*`     | `src/core/*`     |
| `@elements/*` | `src/elements/*` |
| `@modules/*`  | `src/modules/*`  |
| `@styles/*`   | `src/styles/*`   |

---

## Architecture

### Entry & routing

- **Entry:** `index.html` → `src/core/app.ts`
- **Router:** Mithril `m.route` on `document.body`
- **Routes:** defined in `src/core/values.ts` (`$V.routes.list`) and registered in `src/core/app.ts`

| Route                                        | Page                   |
| -------------------------------------------- | ---------------------- |
| `/`                                          | Home                   |
| `/auth`                                      | Login (public)         |
| `/products`, `/connections`, `/repositories` | Data catalog           |
| `/explorer`                                  | SQL / query workbench  |
| `/bi`, `/bi/:id`                             | BI boards              |
| `/threads`                                   | AI chats               |
| `/jobs`, `/workflows`                        | Automation             |
| `/users`, `/roles`, `/company`               | Admin                  |
| `/aimodels`                                  | AI model config        |
| `/efficiency`, `/governance`                 | Analytics placeholders |
| `/bo/companies`, `/bo/admins`                | Back office            |
| `/test`                                      | Internal test page     |

When adding a route: update **`app.ts`**, **`values.ts`**, **`tests/fixtures/appRoutes.ts`**, and E2E fixtures if needed.

### API modes

`$V.api.current` controls endpoints in `values.ts`:

| Mode                     | Data source                            |
| ------------------------ | -------------------------------------- |
| `prototype` (default)    | Static JSON under `public/proto/data/` |
| `staging` / `production` | Remote API hosts                       |

Prototype mode needs no backend - the SPA reads `/proto/data/*.json` directly.

### Global debug handles

In the browser console (dev):

```js
window.m; // Mithril
window.$V; // values / config
window.$U; // utilities
```

### JSX / Mithril

- JSX compiles to `m()` with **`m.Fragment`** for `<>...</>` (see `vite.config.ts` + `vitest.config.ts`).
- Fragments are intentional; use child arrays `[ ... ]` only when a fragment does not compose cleanly.

---

## Testing strategy

Two complementary layers - **not** redundant:

| Layer          | Tool                   | Use for                                 |
| -------------- | ---------------------- | --------------------------------------- |
| Fast unit / UI | Vitest + **happy-dom** | Logic, component mount, mocked HTTP     |
| Real browser   | **Playwright**         | Smoke, navigation, auth, critical flows |

**First-time E2E:**

```bash
npm run test:e2e:install
npm run test:e2e
```

**Use system Chrome/Edge instead of bundled Chromium:**

```bash
# Windows PowerShell
$env:PW_CHANNEL="chrome"; npm run test:e2e

# Linux/macOS
PW_CHANNEL=chrome npm run test:e2e
```

Playwright starts the dev server at `https://localhost:7771` automatically.

---

## Common scenarios

### New developer setup

1. `npm install`
2. Copy/create `.env` if ports differ
3. `npm run dev`
4. `npm test` + `npx tsc --noEmit`

### Add a new page / route

1. Create component in `src/modules/<feature>/`
2. Register in `src/core/app.ts` and `$V.routes.list` in `values.ts`
3. Add route to `tests/fixtures/appRoutes.ts`
4. Add test in `tests/component/pages/all-routes.test.ts` (via fixture)
5. Add proto JSON under `public/proto/data/` if new API paths are needed

### Add proto API fixture

1. Add JSON file to `public/proto/data/`
2. Point endpoint in `$V.api.prototype` (`values.ts`)
3. Extend `tests/fixtures/protoLoader.ts` aliases if URL does not map to filename

### Fix type errors in tests

- Run `npx tsc --noEmit` - Vitest passing does not guarantee types are clean.
- Use `tests/helpers/render.ts` (`TestComponent`) for Mithril mount helpers.
- Prefer `as unknown as T` at mock boundaries, not blanket `any`.

### Build fails on TypeScript

`npm run build` runs `tsc` before Vite. Fix all TS errors; `vite` alone does not type-check.

### SSL certificate warning in browser

Expected in dev - `@vitejs/plugin-basic-ssl` generates a local cert. Playwright sets `ignoreHTTPSErrors: true`.

### Deploy

Requires SSH keys and access to the deploy host configured in `package.json` scripts. Use the appropriate `deploy:*` target; never deploy untested builds to production.

### CI recommendation

```bash
npm ci
npx tsc --noEmit
npm run test:coverage
npm run test:e2e
npm run build
```

---

## Key dependencies

| Area          | Libraries                                 |
| ------------- | ----------------------------------------- |
| UI            | Mithril, Tailwind 4, DaisyUI, Floating UI |
| Charts / maps | ECharts, Leaflet                          |
| Editor        | Monaco, monaco-sql-languages              |
| Rich text     | TipTap                                    |
| Realtime      | SignalR                                   |
| Graphs        | @dagrejs/dagre, gridstack                 |

---

## License

MPL-2.0 (see `package.json`) · Author: BTM

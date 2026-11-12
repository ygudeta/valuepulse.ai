# valuepulse.ai

Data products, ontology and BI platform.

| Folder | What |
|---|---|
| `backend/` | .NET 9 API and libraries (`ValuePulse.Backend.sln`), plus `ValuePulse.Backend.GroundTests` |
| `frontend/` | Mithril/TSX single-page app (Vite, Tailwind with the `vp:` prefix, vitest) |
| `local-dev/` | Scripts to run everything locally (embedded Postgres on 5433, backend on 5276, frontend on 7771) |
| `scripts/` | `import-workspace.sh`: copies a working folder into this repo, leaving out build output and secrets |

## Secrets

No secret is committed. `backend/ValuePulse.Backend/appsettings.json` holds `__SET_VIA_ENV_OR_USER_SECRETS__`
placeholders; set real values with environment variables (`Section__Key=value`) or `dotnet user-secrets`.
The Anthropic key goes in `local-dev/.env.anthropic` (git-ignored). Private keys (`*.pem`, `*.p8`) stay out of git.

## Run locally

```bash
local-dev/start-db.sh          # Postgres on 5433
local-dev/run-backend.sh       # API on 5276
cd frontend && npm install && npm run dev
```

## Tests

```bash
cd backend/ValuePulse.Backend.GroundTests && dotnet test   # live tests run only when their *_OUT variables are set
cd frontend && npx vitest run
```

# DecisionIQ

Optimisation scenarios (LP / MIP) on a product's **certified ontology**. Product → DecisionIQ tab (360 products).

## Flow

```
Certified ontology (entity → table, property → column)
   │  scenario = template + bindings (dataset → entity, field → column) + parameter overrides
   ▼
Backend (DecisionIqService)
   1. refuse unless the ontology is certified
   2. per dataset: SELECT <bound columns> FROM <entity table>  (projection pushdown, source dialect)
      streamed from the source as Arrow (RepositoryService.StreamOnConnectionAsync:
      SQL Server, Oracle, MySQL, PostgreSQL, Snowflake, BigQuery, Databricks)
   3. POST /solve to the solver service with base64 Arrow + field→column mapping
   ▼
decisioniq_api (FastAPI, port 8001): Arrow → DuckDB (rename/cast, data checks) → PuLP model → HiGHS
   ▼
Run stored in Arango (DecisionRun): steps (which entity/table/column/connection, SQL, rows, ms), KPIs vs baseline,
decision tables, charts, resolved parameters (user / data:<dataset.field> / default), data checks.
```

## Templates (`decisioniq_api/templates`)

| Template | Problem | Baseline it is compared with |
|---|---|---|
| `aircraft_recovery` | MIP, time-space network per fleet type, discrete delays, cancel, fleet swap, end-of-day positioning | keep tails, propagate delays, cancel past max delay |
| `supply_network` | LP, plants → DCs → markets for one week; shadow prices of binding capacities | pre-disruption plan scaled down at disrupted sites |
| `shift_scheduling` | MIP roster: one shift/day, hours, max days, rest, time off; understaffing penalised | greedy cheapest-first roster |

A template declares datasets/fields with name hints (used to suggest bindings from the ontology) and parameters with
an optional `source` (`policy.delay_cost`): value = user override → bound data → default.

## Objectives (any template)

Each template publishes its KPIs as linear expressions (`TemplateSpec.objectives`; the first is the weighted
total cost). A scenario's `objective`:

| Mode | Meaning |
|---|---|
| `weighted` (default) | minimise total cost; the cost parameters are the weights |
| `single` + `kpi` | optimise one KPI in its better direction, then the cheapest plan among the best |
| `priority` + `steps[{kpi, tolerance%}]` | lexicographic: best on step 1, keep it within tolerance, then step 2, …; cheapest plan as tie-break |
| `targets[{kpi, op: <=/>=, value}]` | hard bounds in every mode; infeasible targets are reported, not silently relaxed |

`core.optimize` runs one HiGHS solve per step (time limit shared; the tie-break gets 15%). If a later step finds no
plan in its time slice the previous step's plan is kept and the step is marked "Skipped". LP shadow prices come
from the last solve.

## API

- `GET /products/{id}/decisioniq` – ontology entities + columns (with property names), templates with suggested bindings, scenarios, engines, solvers
- `POST|PUT|DELETE /products/{id}/decisioniq/scenarios[/{key}]`
- `POST /products/{id}/decisioniq/scenarios/{key}/run` – synchronous, solver time limit (default 30 s)
- `POST /products/{id}/decisioniq/scenarios/{key}/promote` – adds bound columns that aren't ontology properties to the ontology (normal ontology edit: version + history, certification removed)
- `GET /products/{id}/decisioniq/runs/{run}`

Permissions: read = `productOntologyRead`, save/run = `productQuery`, promote = `productUpdate`.

## Not built yet (shown as unavailable in the UI)

Warehouse pushdown of the data preparation, DuckDB/Spark/Trino on Iceberg (S3/ADLS/GCS), CP-SAT, cuOpt, Gurobi,
async runs for long solves. The airline model prices fleet-type swaps but not same-type tail swaps, so it may move
flights between identical aircraft without need.

## Local

`local-dev/services/docker-compose.yml` service `decisioniq` (vp-decisioniq, :8001); config `DecisionIq:BaseUrl`.
Tests: `cd decisioniq_api && .venv/bin/python -m pytest -q tests`.
Sample data: `~/local-databases/schemas/decisioniq/seed_decisioniq.py` (SQL Server airline_recovery, Oracle SUPPLY_CHAIN,
MySQL retail_workforce) → connections 34/35/36 → products 214 (Airline Recovery 360), 232 (Supply Network 360),
222 (Retail Workforce 360).

# Promoting dashboards and data products between environments

`vpctl` moves **dashboards (PulseBI boards), data products (asset and 360) with their models — ontology, semantic
views and KPIs — and the saved queries they use** from one environment to another — dev → test → prod — or between two companies on one server.

## Why ids can't just be copied
Every id is environment-specific: table keys are a hash that includes the connection id, products and saved queries
are database ids, people are user ids, and widget SQL contains physical names (`VALUEPULSE_DEV.GOLD.SALES`) and
saved-query CTEs (`cte_source_33`). An **export** therefore writes a bundle of *logical references*:

| In the source | In the bundle | Resolved in the target by |
|---|---|---|
| connection id | connection **name** | same name, or the mapping file |
| table key | connection + database + schema + table | the target catalog (sync the connection first) |
| product id | kind + **name** | same kind + name (created if missing) |
| saved query id, `cte_source_N` | query **name**, `{{query:q1}}` | same name (created if missing) |
| person id | **email** | same email; otherwise the importer, with a warning |
| dashboard key | same key | same key (or `c<company>-<key>` when that key is another company's) |

`plan` resolves everything in the target and shows what would be created, updated or is missing — and changes
nothing. `apply` re-runs the plan and **refuses if it has any error**, so nothing is promoted half-way; then writes in
dependency order (asset products → 360 products → semantic views and KPIs → ontologies → saved queries → dashboards).

**Models.** A product's **ontology** travels as curated (entities, relationships, actions, rules); its table mappings
are remapped and the concept graph is rebuilt in the target, the version goes up, the history records "promoted",
and a certified ontology must be certified again. **Semantic views** are keyed by the target's table, with the
table/column snapshot taken from the target catalog. **KPIs** are matched by title and SQL (one to one — tables often
have several KPIs with the same title) and re-validated against the target's data. When the bundle carries a 360
product's ontology, the target doesn't run AI discovery for it. Running it again changes nothing
(`unchanged`). **Rollback** = apply the previous bundle from git.

Not promoted (by design): sharing, grants, alerts, subscriptions and ontology automations (people and groups differ);
KPI test results (re-validated in the target); certifications (a promoted change to a certified dashboard or ontology
needs certifying again in the target).

## Setup (once per environment)
1. Create the target connections and **sync their catalogs** (the tables must exist there).
2. In each environment create an **integration** (Access management → Integrations) with a role that can read
   dashboards and products (source) or create and update them (target: `bi:biBoardCreate/Update`,
   `products:productCreate/Update`).
3. `vpctl.json` lists the environments' URLs; credentials come from the environment:
   `VPCTL_DEV_CLIENT_ID`, `VPCTL_DEV_CLIENT_SECRET`, `VPCTL_PROD_CLIENT_ID`, `VPCTL_PROD_CLIENT_SECRET`.
4. A **mapping file** per target for names that differ (see `mapping.example.json`):
   ```json
   { "connections": { "Snowflake dev": "Snowflake prod" },
     "databases":   { "Snowflake dev": { "VALUEPULSE_DEV": "VALUEPULSE_PROD" } } }
   ```
   `"replaceKpis": true` makes the bundle's KPIs the promoted tables' only KPIs (others on those tables are removed;
   the plan lists them as `delete`) — used by `seed/seed.sh`, where the connection's first sync generated its own.
   Database renames are applied to the SQL text too (only where the name qualifies a table:
   `VALUEPULSE_DEV.GOLD.X`, `"VALUEPULSE_DEV"."GOLD"`, `` `dev`.`gold` ``, `[dev].[dbo]`).

## Day to day
```bash
vpctl export --env dev  --boards 3375643 --products 208 -o bundles/thrombosis.json
git add bundles/thrombosis.json && git commit -m "Thrombosis dashboard v2"     # review the diff in a pull request
vpctl plan   --env prod bundles/thrombosis.json --map mappings/prod.json        # CI on the pull request
vpctl apply  --env prod bundles/thrombosis.json --map mappings/prod.json        # CI on merge (or a release)
```
Exit codes: 0 ok, 1 the plan/apply has errors, 2 usage or connection problems. Every export and apply is in the
audit log (`promotion.export`, `promotion.apply`). The API behind it: `POST /promotion/export | plan | apply`.

`ci/promote.yml` is a GitHub Actions example (plan on pull requests, apply on merge to `main`).

## Local test
`mkprod.js` creates **Promotion Target (prod)** (company 4, admin user `admin@promotion.test`, a copy of the
Thrombosis connection); sync its catalog, mint tokens for users 2 and 26, then `promotion_test.py`.

# ValuePulse

Business teams want answers from data, and AI can now write the query, build the dashboard and explain the result. But an
answer is only worth acting on if the data behind it is trusted: the right table, the agreed meaning of each metric, data
that passed its quality checks, and access that respects who may see what. ValuePulse is a data product platform that
builds that trust layer from your warehouse metadata and puts it in front of every AI answer, dashboard and query.

It enables data teams to:

- **Discover:** connect warehouses, extract schemas, profile columns and classify every column by kind and sensitivity.
- **Define:** package tables into data products, generate an ontology and a business glossary, and certify them.
- **Verify:** run quality checks and scheduled quality reports with drift detection, and route issues to an owner.
- **Govern:** grant access where people consume data (the data product); raw tables stay with technical roles.
- **Answer:** let business users ask questions (PulseIQ) and build AI dashboards (PulseBI) that show whether each source
  is certified and healthy.

> **License.** ValuePulse is distributed under the [MIT License](./LICENSE). This repository is private and is not
> accepting external contributions.

```mermaid
flowchart LR
  subgraph Sources
    DBX[Databricks] & SF[Snowflake] & BQ[BigQuery] & RDB[(Postgres · MySQL ·<br/>SQL Server · Oracle)]
  end
  Sources -->|schemas, profiles, samples| API[ValuePulse API<br/>.NET 9]
  API <--> Graph[(ArangoDB<br/>ontology, lineage,<br/>quality graph)]
  API <--> Vec[(Qdrant<br/>embeddings)]
  API <--> App[(Postgres<br/>users, roles, grants,<br/>products, boards)]
  API <-->|agents| LLM[Claude models]
  API --> Jobs[Hangfire<br/>scheduled checks & reports]
  UI[Web app<br/>PulseIQ · PulseBI · Products · Explorer] <--> API
```

## Key Features

- **Data products.** Group tables into asset products and 360 products, each with an owner, a lifecycle (draft →
  certified → archived), access requests and time-bound grants.
- **Ontology and glossary.** AI drafts business terms, definitions and relationships from metadata and sample data;
  stewards edit and certify them. Certification is versioned, and boards check it before they call themselves trusted.
- **Column classification.** Every column gets a *kind* (identifier, measure, category, date, location, text, flag, with
  a unit) and a *sensitivity* (public → restricted, with regulations such as GDPR or PCI). Pattern checks on real values
  (emails, card numbers with Luhn, IBANs, phone numbers) come first; AI fills the gaps; a person's edit is never
  overwritten, and AI suggestions wait for review.
- **Data quality.** Checks for completeness, uniqueness, ranges, allowed values, validity, referential integrity and
  freshness, suggested from each column's classification. Failing checks open issues with an owner; "Why did this
  fail?" pulls the failing rows and patterns and explains them. Issues can be assigned, accepted for a while, or reopened.
- **Quality reports.** A three-step wizard (report → columns → schedule) runs a report on a schedule. Each run shows an
  AI bottom line, row growth, value mix, numeric distributions, blanks and duplicates, and flags drift across runs
  (population stability index, value moves, median shifts). A trends view follows each measure run by run.
- **Access control.** Roles carry scoped permissions; resources carry grants. Table views are for technical roles only,
  and when a data product built on a table is restricted, that restriction flows down to the table: the stricter of the
  two wins. Ready-made roles (Business user, Data steward, Data engineer) and a Technical/Business label on every role
  make the split visible.
- **PulseIQ and PulseBI.** Ask questions in plain language, or have an agent build a multi-page dashboard. Answers and
  widgets name their sources, and boards show whether those sources are certified and passing their checks.
- **Explorer.** A SQL editor (Monaco) over connected sources, with saved queries and AI help.

## Software Components

| Component | Technology | Role | Default port (local) |
| --- | --- | --- | --- |
| Web app | Mithril 2 + TSX, Vite, Tailwind CSS 4 (`vp:` prefix), ECharts, Monaco | UI for PulseIQ, PulseBI, Products, Explorer, Operations | 7771 (https) |
| API | ASP.NET Core (.NET 9), SignalR, Hangfire | REST and realtime API, agents, scheduled jobs | 5276 |
| App database | PostgreSQL | Users, roles, grants, products, boards, Hangfire jobs | 5433 |
| Graph | ArangoDB | Ontology, lineage, column definitions, quality rules, runs, reports | — |
| Vector store | Qdrant | Embeddings for search and grounding | — |
| SQL parsing | Python (sqlglot, FastAPI), in `backend/Valuepulse.Sqlglot` | Dialect-aware SQL parsing and transpiling | — |
| Optional | OpenSearch, RabbitMQ (EasyNetQ), Airflow, Azure Key Vault | Search, messaging, external pipelines, secrets | — |

Connectors: Databricks, Snowflake, BigQuery, PostgreSQL, Redshift, MySQL, SQL Server and Oracle.

### AI models

Chat and agents run on Claude models through the Anthropic API; embeddings use Azure OpenAI. Models are chosen per task
in the `Ai` section of `appsettings.json`:

| Setting | Role |
| --- | --- |
| `Ai:Defaults` | The default model for every task (a fast Claude model). |
| `Ai:Routing` | Per-task overrides, e.g. a stronger model for BI dashboards and for the ontology agent. |
| `Ai:Providers` | Provider endpoints (Anthropic, Azure OpenAI). |

The catalog of selectable models is `backend/ValuePulse.Backend/Data/ai-models-us-catalog.json`. The Anthropic key is
read from `Anthropic:ApiKey` and falls back to the `ANTHROPIC_API_KEY` environment variable.

## Quickstart (local)

You need the .NET 9 SDK (with `dotnet-ef`), Node.js 20+, an Anthropic API key, an Azure OpenAI key for embeddings, and
access to an ArangoDB and a Qdrant instance.

1. Clone the repository:

   ```bash
   git clone https://github.com/ygudeta/valuepulse.ai.git && cd valuepulse.ai
   ```

2. Provide secrets. `backend/ValuePulse.Backend/appsettings.json` holds `__SET_VIA_ENV_OR_USER_SECRETS__` placeholders;
   set real values with `dotnet user-secrets` or environment variables (`Section__Key=value`):

   ```bash
   cd backend/ValuePulse.Backend
   dotnet user-secrets set "Arango:serverUrl"  "https://<host>:8529"
   dotnet user-secrets set "Arango:password"   "<password>"
   dotnet user-secrets set "Qdrant:Host"       "<host>"
   dotnet user-secrets set "Qdrant:ApiKey"     "<key>"
   dotnet user-secrets set "AzureOpenAI:Key"   "<key>"
   dotnet user-secrets set "Jwt:SigningKey"    "$(openssl rand -base64 48)"
   cd ../..
   echo 'export ANTHROPIC_API_KEY=sk-ant-...' > local-dev/.env.anthropic && chmod 600 local-dev/.env.anthropic
   ```

   In `local-dev/run-backend.sh`, set `Authentication__Provisioning__BootstrapSuperadminEmails__0` to your email: that
   account becomes Superadmin on first sign-in.

3. Start the app database (embedded Postgres 17 on port 5433, user and password `postgres`) and apply the migrations:

   ```bash
   (cd local-dev && npm install) && local-dev/start-db.sh
   export ConnectionStrings__DefaultConnection="Host=localhost;Port=5433;Database=valuepulse;Username=postgres;Password=postgres"
   (cd backend/ValuePulse.Backend && dotnet ef database update)
   ```

4. Start the API on port 5276:

   ```bash
   local-dev/run-backend.sh
   ```

5. Point the web app at the local API, start it and open <https://localhost:7771>:

   ```bash
   printf 'VITE_API_ROOT=/local-api\nVITE_API_PROXY_TARGET=http://localhost:5276\n' > frontend/.env.local
   cd frontend && npm install && npm run dev
   ```

   The proxy keeps the API on the same site as the app, which the sign-in cookies need.

6. Connect a warehouse under **Operations → Connections**, open a table, and generate its details. ValuePulse profiles
   the columns, classifies them and proposes descriptions. Columns that need a person's look are flagged for review.

7. Open the table's **Quality** tab and choose **Create quality report**. Pick the columns, accept the suggested checks,
   and set a schedule. Each run adds a report with its bottom line on top. For example (illustrative values):

   ```text
   aircraft quality checks · Every day at 06:00

   Bottom line   The fleet table is usable. One thing moved: the share of "maintenance"
                 status rose from 4% to 11% over the last runs.
   Checks        14 passed · 1 failed · 0 blocking
   Drift         status: shifting · seats: stable · delivery_date: stable
   ```

8. Try access as a business user. Create a role from the **Business user** template and assign a user to it. That user
   can open data products and boards, but a table view answers:

   ```text
   You don't have technical access to this table. Ask for access to a data product built on it instead.
   ```

   And when a data product built on that table is restricted, a technical user without access to that product gets:

   ```text
   This table is restricted by the data product "Airline Aircraft Fleet Inventory Product". Ask its owner for access.
   ```

## How it works

ValuePulse works in four stages: it reads the sources, people certify what it drafts, checks keep the data honest, and
every answer carries that trust with it.

**Read.** For each connected table, the API extracts the schema, profiles every column (counts, blanks, distinct values,
ranges, top values) and stores the result in the graph. Column classification runs on the profile and a sample:

1. Pattern evidence: the share of values that look like emails, card numbers, IBANs, phone numbers, IDs, dates or
   currency.
2. AI classification for what patterns can't settle, in batches, with examples from sensitive columns masked first.
3. Review: anything uncertain or sensitive is flagged; a steward confirms it with one click, and their choice sticks.

**Certify.** Tables are grouped into data products. Agents draft each product's ontology (entities and relationships)
and glossary (terms, definitions, synonyms, metrics). Stewards edit and certify them; each certification records who,
when and which version.

**Check.** Quality checks are suggested from classification (a category gets allowed values, a measure a learned range,
an identifier uniqueness) and run as SQL against the warehouse, counting every failing row rather than sampling.
Scheduled reports compare each run with the last one and with a rolling baseline, and a finding has to persist across
runs before it is called drift. Failed checks open issues with an owner and land in that person's inbox.

**Answer.** When PulseIQ answers a question or PulseBI builds a board, the agent is grounded in the certified glossary
and ontology. Each board runs trust checks (certified glossary, certified product, sources passing their quality
checks) and shows the result, so a reader knows whether to act on the number.

## Repository layout

| Folder | What |
| --- | --- |
| `backend/` | .NET solution (`ValuePulse.Backend.sln`): API, models, connectors, repository, agents, ETL, plus Python services (sqlglot, NLP) and Airflow DAGs |
| `backend/ValuePulse.Backend.GroundTests` | Unit and live tests; live tests run only when their `*_OUT` environment variables are set |
| `frontend/` | Web app, with vitest unit tests and Playwright end-to-end tests |
| `local-dev/` | Scripts that run everything locally |
| `scripts/` | `import-workspace.sh`: copies a working folder into this repo, leaving out build output and replacing secrets |

## Tests

```bash
cd backend/ValuePulse.Backend.GroundTests && dotnet test
cd frontend && npm test            # vitest
cd frontend && npm run test:e2e    # Playwright
```

## Secrets

No secret belongs in this repository. Configuration files hold placeholders; real values go in environment variables,
`dotnet user-secrets` or Azure Key Vault. Private keys (`*.pem`, `*.p8`), `local-dev/.env.anthropic` and `.env.local`
files are git-ignored. To bring in new work, use `scripts/import-workspace.sh`: it strips secrets and fails if any
secret-looking value is left.

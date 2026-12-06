# valuepulse

valuepulse is an open-source, self-hosted AI workspace that runs in your infrastructure, on your own data platforms,
documents and tools, with the models and controls you choose. It brings together what is usually spread across separate
products: a chat assistant like ChatGPT or Claude, documents with AI help like Google Docs with Gemini or Microsoft 365
with Copilot, dashboards, meetings and decision planning.

- **Chat and work in one place:** ask questions of your data, write documents, build dashboards, plan and record
  meetings.
- **Files in your own storage:** documents, recordings and exports are kept in your own S3, Azure Data Lake or Google
  Cloud Storage bucket, at object-storage prices, with no per-user storage quota.
- **One assistant across all of it:** it can work with your documents, meeting recordings, chats and data products, and
  only sees what each person has access to.

### Why it exists

The project is an attempt at an open alternative to these tools that anyone can run and change. It focuses on a few
problems with relying on hosted AI suites:

- **Conversations are stored by the provider.** Chats often contain plans, know-how and decisions; with hosted AI tools
  that history lives on the provider's side. Here, chats, generated documents, recordings and notes are stored in your
  own database and storage. You decide how long to keep them, and can export or delete them.
- **The model is tied to the suite.** Here you choose the model per feature, and switching does not touch your history
  or files (see [AI models](#ai-models)). Hosted models from Anthropic, OpenAI, Google and others work, and so do
  open-weight models such as GLM, Llama, Qwen, Mistral or gpt-oss that you run yourself.
- **Data leaves your network.** With a hosted model, each prompt is processed by that provider while the history stays
  with you. With an open-weight model on your own hardware, prompts, answers, files and data never leave your network,
  including on an air-gapped setup.
- **Storage is capped and priced per seat.** Object storage costs a few cents per gigabyte per month, and you can add
  capacity as you need it.
- **Every tool has its own permissions and search.** Here, chats, files, dashboards and data share one access model and
  one audit log.

| Module | Think of it as | What it does |
|---|---|---|
| **PulseIQ** | ChatGPT or Claude, for your company | A chat assistant with two modes. **Chat** answers from the web, your documents and your data products, with sources and deep research. **Work** researches a topic and writes the finished file: a Word report, a deck, a workbook or a PDF. |
| **WorkIQ** | Google Drive or SharePoint, plus Docs, Sheets, Slides and a wiki | Modern file storage on top of your own S3, ADLS or GCS (or an existing Google Drive / SharePoint), with editors for documents, spreadsheets and presentations, a team wiki, sharing, comments and version history. PulseIQ writes and edits alongside you, and every file shows what data it was built from and where it is stored. |
| **CollabIQ** | Gmail or Outlook, Google Calendar, Slack or Teams, Meet, and Loom | Mail, calendar, chat channels, video meetings and screen recordings in one place, with PulseIQ summarising threads, meetings and recordings. |
| **PulseBI** | Power BI, Tableau or Looker, built by asking | Dashboards you describe in plain words, with maps, forecasts and what-if parameters, subscriptions and alerts, PowerPoint export, and migration of existing Power BI or Tableau dashboards. |
| **Products** | A data catalog and semantic layer | Connect Databricks, Snowflake, BigQuery and databases; profile and classify every column; package tables into certified data products with an ontology, a glossary, KPIs, quality reports and lineage. Semantics export as open Apache Ossie YAML. |
| **Explorer** | A SQL workbench plus a spreadsheet | Run a query two ways: **compute pushdown** (it runs inside Databricks, Snowflake or BigQuery) or **credential vending** (Trino, Spark or DuckDB read the same Iceberg tables through the catalog with short-lived credentials, so one query can join tables from Databricks, Snowflake and BigQuery without copying data). Then work on up to 2 million rows in the browser like a spreadsheet: filter, group with subtotals, calculated columns and quick calcs (% of total, running total, rank, moving average). Turn those steps back into SQL, and **save the result to the source** as a view or table. |
| **DecisionIQ** | An operations-research team in a box | Optimisation (staffing, crew recovery, supply plans) on certified data, with business rules, scenario comparison and plans published back to the source. |
| **Access & governance** | Your identity and admin console | Users, teams and roles, access requests, two-step sign-in, audit log, and Microsoft Entra groups that keep teams in sync automatically. |

**What ties it together:** every answer, file, dashboard and plan is built on a *certified data product*, so you can see
which tables it used, what each metric means, whether the data passed its quality checks, and who is allowed to see it.

> **License.** ValuePulse is distributed under the [MIT License](./LICENSE). This repository is private and is not
> accepting external contributions. The optional sample data (the [BIRD](https://bird-bench.github.io/) dev set and the
> sample data products in `seed/` built from it) is under CC BY-NC 4.0, non-commercial use with attribution: see
> [seed/LICENSE-DATA.md](seed/LICENSE-DATA.md).

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/media/valuepulse-fit-dark.svg">
  <img alt="How valuepulse fits: the modules and AI tools on top of certified data products built from your data sources" src="docs/media/valuepulse-fit-light.svg">
</picture>

## Key Features

ValuePulse is a set of modules that share one trust layer: the certified data product. The same product answers chat
questions, feeds documents, powers dashboards and runs optimisations.

### PulseIQ: ask anything, then turn the answer into a document

<!-- video: 07-pulseiq -->
[![PulseIQ: web search, deep research and Work mode](docs/media/videos/07-pulseiq-preview.webp)](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/07-pulseiq.mp4)  
▶ **[Watch: PulseIQ: web search, deep research and Work mode](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/07-pulseiq.mp4)** (3:13)
<!-- video: 01-pulseiq-to-workiq -->
[![From a PulseIQ answer to a WorkIQ document](docs/media/videos/01-pulseiq-to-workiq-preview.webp)](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/01-pulseiq-to-workiq.mp4)  
▶ **[Watch: From a PulseIQ answer to a WorkIQ document](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/01-pulseiq-to-workiq.mp4)** (2:15)

A conversational workspace with two modes, **Chat** and **Work**, grounded in your company's certified data.

**Chat mode** answers from the right source automatically:

- **Routing.** A supervisor agent sends each question to a data product, company knowledge (catalog, dashboards, KPIs,
  WorkIQ files), the web, or connected apps (Gmail, Google Drive, Calendar, Microsoft 365, MCP servers), or asks several
  at once and merges the answers. Type `@Airline 360` to pin a question to one data product.
- **Ontology-traced answers.** The question visibly walks the product's ontology (e.g. Flight → Airport) while PulseIQ
  thinks. The answer shows *how we traced it*, the key figures, an answer graph of the actual records and the SQL behind
  it. Places with latitude and longitude are plotted on a map.
- **Based on.** Every answer names what it used: which product, which tables, which certified definitions.
- **Deep research** runs multi-step investigations on a data product. Questions can be dictated, or asked in a
  hands-free voice conversation. Chats are saved and can be shared with colleagues or the whole company.

**Work mode** turns research into finished **Word, PowerPoint, Excel or PDF** files:

- PulseIQ plans the storyline, then researches the data product, company sources, the web and your apps in parallel; a
  live panel shows every step.
- Documents are data analyses, not text summaries: KPI tiles, **native, editable charts** in Word and PowerPoint, a
  compact table, and a *Based on* line under every visual. Workbooks get real formulas and native charts.
- **Numbers come from query results, never from the model.** A visual that doesn't match the data is dropped.
- Iterate in plain language ("make this a 5-slide deck for the ops leadership team"), then save to WorkIQ or Google Drive.

### WorkIQ: a modern Drive on your own storage

<!-- video: 08-workiq -->
[![WorkIQ: documents, sheets, decks and the wiki with PulseIQ](docs/media/videos/08-workiq-preview.webp)](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/08-workiq.mp4)  
▶ **[Watch: WorkIQ: documents, sheets, decks and the wiki with PulseIQ](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/08-workiq.mp4)** (3:24)

A Google Drive / SharePoint-style file workspace with AI built in.

- Documents, spreadsheets and presentations with familiar menus, downloads, smart chips and comments, plus a PDF viewer.
- Folders, labels, Starred, Recent, Shared with me, Trash and a Wiki. Share with people or roles; files stay private until
  shared.
- **Ask WorkIQ:** an AI assistant that researches and writes. `@` mention a data product, table, KPI, dashboard or file to
  ground it.
- **Your storage, your account.** Files live in **your own Amazon S3 or Azure Data Lake Storage / Blob**, the lakehouse
  idea applied to documents, with storage that grows as you need. The details panel shows each file's exact storage path.
- **Lineage for documents.** A file made by PulseIQ records what it was **built from**, the data product and the tables
  behind its figures, and appears on that product's lineage.

### CollabIQ: mail, calendar, chat, meetings and recordings in one place

<!-- video: 06-collabiq -->
[![CollabIQ: Maya's Monday morning](docs/media/videos/06-collabiq-preview.webp)](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/06-collabiq.mp4)  
▶ **[Watch: CollabIQ: Maya's Monday morning](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/06-collabiq.mp4)** (2:29)

- **Mail** with AI drafting, **calendar** invitations and repeating meetings, **chat** one-to-one and in groups, and
  **video meetings**.
- **Recordings:** a browser Companion for Loom-style screen recordings shared with a link.
- **Transcripts and AI notes** for meetings and recordings.
- **Searchable from PulseIQ:** emails, chats, meetings and recordings can be found from Chat and Work modes, and each
  person sees only what they may see.
- **Self-hosted**, with an address per environment (e.g. `name@collabiq.<your-domain>`). Receiving mail needs inbound
  port 25 open; many clouds block outbound port 25, so mail to outside addresses goes through a relay such as Amazon SES
  or SendGrid.

### PulseBI: dashboards built by asking, for every business user

<!-- video: 05-pulsebi -->
[![PulseBI: a dashboard built by asking](docs/media/videos/05-pulsebi-preview.webp)](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/05-pulsebi.mp4)  
▶ **[Watch: PulseBI: a dashboard built by asking](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/05-pulsebi.mp4)** (3:32)

An agentic BI tool that needs no analyst: add a data product you have access to, ask your business question, and
PulseBI builds the dashboard; keep asking to refine it.

- **Interactive at scale.** Widgets stream data as Apache Arrow into an in-browser DuckDB engine, so filtering and
  drilling stay fast without re-querying the warehouse.
- **Analytics built in:** quick calculations, trend lines, forecasts, reference lines and what-if parameters.
- **Grounded in business meaning.** The builder uses the product's certified glossary, KPIs and ontology, so "on-time
  rate" means the certified definition. You can also talk to the builder by voice.
- **Accessible colours:** a validated default palette and Tableau-style *Edit Colors* for field values.
- **Delivery:** subscribe a dashboard daily, on weekdays, weekly or monthly, with the dashboard deck attached (PDF or
  PowerPoint), or get an alert when a KPI crosses its threshold.
- **Dashboard to deck:** export the whole board as a presentation.

**Why PulseBI:**

1. **Any platform.** PulseBI builds on data products over Databricks, Snowflake, BigQuery, PostgreSQL, MySQL, SQL
   Server, Oracle, and Iceberg tables through Trino, Spark or DuckDB, and can combine them.
2. **Ontology-grounded answers.** Questions follow the product's certified ontology, glossary and KPI definitions, and
   every answer shows how it was traced.
3. **What-if and forecasting** inside the dashboard, not only descriptive charts.
4. **Native, editable PowerPoint export** with real charts.
5. **One workspace.** The same data product powers chat answers, Work documents, dashboards and DecisionIQ.

### Products: composable, certified data products

<!-- video: 02-build-a-data-product -->
[![Building a certified data product](docs/media/videos/02-build-a-data-product-preview.webp)](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/02-build-a-data-product.mp4)  
▶ **[Watch: Building a certified data product](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/02-build-a-data-product.mp4)** (4:22)

Build a 360° view of the business, such as **Airline 360** or **Customer 360**, by composing data assets from any
connected platform. Each product has an owner, a lifecycle (draft → certified → archived) and carries what makes it
trustworthy:

- **Ontology.** Business entities (Flight, Airport, Aircraft, Crew…), their relationships and **actions**, with row- and
  column-level security. Products are exposed to AI agents through **MCP** and can run **automations**.
- **Glossary and KPIs.** AI drafts terms, definitions and relationships from metadata and sample data; stewards edit and
  certify them, and certified definitions are applied exactly when someone uses those words. Certification is versioned.
- **Column classification.** Every column gets a *kind* (identifier, measure, category, date, location, text, flag, with
  a unit) and a *sensitivity* (public → restricted, with regulations such as GDPR or PCI). Pattern checks on real values
  (emails, card numbers with Luhn, IBANs, phone numbers) come first; AI fills the gaps; a person's edit is never
  overwritten.
- **Data quality.** Completeness, uniqueness, ranges, allowed values, validity, referential integrity and freshness
  checks, suggested from each column's classification. Failing checks open issues with an owner, and "Why did this fail?"
  explains the failing rows. Scheduled **quality reports** flag drift across runs (population stability index, value
  moves, median shifts).
- **Lineage.** Table and column lineage (from Unity Catalog's column lineage on Databricks), refreshed nightly when
  something changes.
- **Access.** Request-and-approve data access with time-bound grants. Raw tables stay with technical roles; a
  restriction on a product flows down to its tables, and the stricter of the two wins.
- **Promotion.** Move products, dashboards and saved queries between environments (dev → prod).

### Explorer: a SQL workbench plus a spreadsheet

<!-- video: 04-explorer -->
[![Explorer: SQL across composable engines](docs/media/videos/04-explorer-preview.webp)](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/04-explorer.mp4)  
▶ **[Watch: Explorer: SQL across composable engines](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/04-explorer.mp4)** (3:28)

- **An AI agent** writes, explains and fixes queries using the product's business context.
- **Engine composability.** Push a query down to the source (a Databricks SQL warehouse, Snowflake or BigQuery), or run it
  on an open engine (**DuckDB, Spark or Trino**) that reads the **same Iceberg tables through their REST catalogs** (Unity
  Catalog, Snowflake Horizon, BigLake) with credentials vended by the catalog, without copying data. Name tables by their engine catalog
  (`dbx_….sales.orders JOIN sf_….acme_sales.customers`) to **join Databricks, Snowflake and BigQuery tables in one
  query**; you need query access to every table in it.
- **Large results:** a canvas grid opens a million rows in seconds (Arrow + DuckDB in the browser).
- **Spreadsheet-style transforms, Sigma-like:** filter, sort, group with subtotals, calculated columns with formulas
  (`Delay hours = [dep_delay] / 60`) and quick calcs (% of total, running total, rank, change vs previous, moving
  average), all on the loaded rows without re-running the query.
- **From grid back to SQL and back to the source:** *Apply to query* writes the grid's steps into the SQL; *Save to
  source* writes the result to Databricks, Snowflake, BigQuery or a database as a new view or table (with write-back
  permission), or an open engine writes it to an Iceberg table.

### DecisionIQ: optimisation on certified data

<!-- video: 03-decisioniq-hurricane -->
[![DecisionIQ: recovering a hurricane day](docs/media/videos/03-decisioniq-hurricane-preview.webp)](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/03-decisioniq-hurricane.mp4)  
▶ **[Watch: DecisionIQ: recovering a hurricane day](https://github.com/ygudeta/valuepulse.ai/releases/download/demo-videos-2026-12/03-decisioniq-hurricane.mp4)** (3:15)

A decision engine that runs **linear and mixed-integer optimisation** (HiGHS) directly on certified ontology objects.
Pick the objects, define the **objective** (e.g. minimise disruption cost), add **constraints** (weather closures,
grounded aircraft, crew limits, airport capacity), and the solver returns the optimal plan; compare scenarios side by
side.

*Example, airline disruption recovery:* with storms and grounded aircraft as constraints, the solver re-plans in about two
seconds, cutting total disruption cost from **610,524 to 162,296** and avoiding all **7 cancellations**.

### Across everything

Single sign-on, two-step verification, roles and teams in Access Management, data access requests, audit logging, and
connection secrets encrypted at rest.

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

You choose which models run, for the whole company and per feature, on **Settings → AI Models** (for example meeting
notes on a small, inexpensive model and research on a large one). Supported providers, as listed on that page:

- **Hosted models** (you add your own key or connection):
  - **Model makers:** Anthropic (Claude), OpenAI (GPT), Google Vertex (Gemini), xAI (Grok)
  - **Clouds and platforms:** Amazon Bedrock, Azure, Azure Cognitive Services, Databricks (your own model-serving
    endpoints), SAP AI Core, NVIDIA, Scaleway, OVHcloud, STACKIT, DigitalOcean, Nebius
  - **Inference services and gateways:** Groq, Cerebras, Together AI, Fireworks AI, DeepInfra, Baseten, Hugging Face,
    OpenRouter, Cloudflare Workers AI and AI Gateway, Vercel AI Gateway, Helicone, and others
- **Open-weight models you run yourself:** GLM, Llama, Qwen, Mistral, gpt-oss and others through **Ollama** or
  **LM Studio**, or any OpenAI-compatible server (for example vLLM) by setting its base URL.

Out of the box, chat and agents use Claude models through the Anthropic API, and embeddings use OpenAI
`text-embedding-3-small`. Server defaults live in the `Ai` section of `appsettings.json`:

| Setting | Role |
| --- | --- |
| `Ai:Defaults` | The default model for every task (a fast Claude model), and `Ai:Defaults:Embeddings` for search embeddings. |
| `Ai:Routing` | Per-task overrides, e.g. a stronger model for BI dashboards and for the ontology agent. |
| `Ai:Providers` | Provider endpoints, including OpenAI-compatible base URLs for self-hosted models. |

The catalog of selectable models is `backend/ValuePulse.Backend/Data/ai-models-us-catalog.json`. The Anthropic key is
read from `Anthropic:ApiKey` and falls back to the `ANTHROPIC_API_KEY` environment variable.

## Quickstart (Docker)

You need Docker (Docker Desktop, or Docker Engine with Compose 2.24 or later) with about 8 GB of memory, and an
Anthropic API key. An OpenAI API key is optional and adds search indexing, web search, dictation and transcripts.

1. Clone the repository and run the setup:

   ```bash
   git clone https://github.com/ygudeta/valuepulse.ai.git && cd valuepulse.ai
   ./setup.sh --email you@example.com
   ```

   It asks for the API keys (or reads `ANTHROPIC_API_KEY` and `OPENAI_API_KEY`), generates every password and key into
   `deploy/.env` (git-ignored), downloads the WorkIQ editors (about 70 MB, once), builds the images (10–20 minutes the first time), starts PostgreSQL, ArangoDB, Qdrant,
   SQLGlot, DecisionIQ, Gotenberg, the API and the web app, applies the database migrations, and prints the address:
   <http://localhost:8080>. Run it again at any time to update; data and passwords are kept.

2. Sign in. `./setup.sh signin-link` prints a private link that signs in `you@example.com`; that first sign-in creates
   your company and makes you its Superadmin. Only the email given to `--email` becomes Superadmin (not whoever signs
   in first), so a server reachable by others can't be claimed by someone else. As Superadmin you then add people,
   teams and roles under **Access Management**.

   To let people sign in with their work accounts, register your own Google, Microsoft (Entra ID) or GitHub OAuth
   client with the redirect URIs `https://<your-domain>/signin-google`, `/signin-microsoft` and `/signin-github`, and
   pass `GOOGLE_CLIENT_ID` / `GOOGLE_CLIENT_SECRET`, `MICROSOFT_CLIENT_ID` / `MICROSOFT_CLIENT_SECRET` /
   `MICROSOFT_TENANT_ID` or `GITHUB_CLIENT_ID` / `GITHUB_CLIENT_SECRET` to `./setup.sh`
   ([deploy/README.md](deploy/README.md#setupsh)). The repository ships with no OAuth clients: each install uses its own.

3. Optional parts, added to the same command:

   | Option | Adds |
   | --- | --- |
   | `--with engines` | Trino and Spark, to query Iceberg tables from Databricks, Snowflake and BigQuery catalogs |
   | `--with airflow` | Apache Airflow for pipelines |
   | `--with collab` | CollabIQ mail, calendar and video meetings |
   | `--with all` | all three |
   | `--with-samples` | PostgreSQL, MySQL, SQL Server and Oracle sample databases (the [BIRD](https://bird-bench.github.io/) dev set and the DecisionIQ samples), then sample data products (`seed/seed.sh`). About 30–45 minutes and 6 GB more memory; `--sample-engines postgres,mysql` is lighter |
   | `--domain valuepulse.example.com` | a server with its own domain: HTTPS on ports 80 and 443 |
   | `--port 8081`, `--project name` | another local port; a second install on the same Docker host |

   **Sample data on Snowflake, Databricks or BigQuery (Iceberg).** `seed/warehouses/seed-warehouse.sh
   snowflake|databricks|bigquery` loads two BIRD samples into Apache Iceberg tables in your warehouse, connects
   ValuePulse to them, registers the Iceberg catalog on your Trino/Spark/DuckDB engines and adds the sample data
   products. Run it with `--check` first: it only reads and lists what is missing. `--dry-run` prints every call;
   `--teardown` removes it all.

   | Warehouse | To create | To read in ValuePulse | For the engines (Iceberg REST) |
   | --- | --- | --- | --- |
   | Snowflake | `CREATE DATABASE` (or `CREATE SCHEMA` in yours), `USAGE` on the warehouse and the external volume | `USAGE` + `SELECT` | a key pair on the user, a network policy that allows the engines |
   | Databricks | `CREATE CATALOG` (or `USE CATALOG` + `CREATE SCHEMA`), `CAN USE` on a SQL warehouse | `USE CATALOG/SCHEMA` + `SELECT` | the metastore's **External data access** on, and `EXTERNAL USE SCHEMA` |
   | BigQuery | `bigquery.dataEditor` + `jobUser`, a BigLake (Cloud resource) connection whose account may write the bucket | `bigquery.dataViewer` + `jobUser` | the BigLake API and `roles/biglake.viewer`, a catalog with vended credentials |

   Details: [seed/README.md](seed/README.md#warehouses-optional) and
   [Iceberg on Snowflake, Databricks and BigQuery: permissions and external access](guide/data-products/iceberg-warehouse-permissions.md).

   `./setup.sh status`, `./setup.sh logs api`, `./setup.sh stop` and `./setup.sh down` manage it. To run it on a new
   Azure, AWS or Google Cloud VM instead, see [deploy/README.md](deploy/README.md).

**Which AI key does what.** Chat, agents, documents, dashboards and descriptions use Claude through the Anthropic key.
The OpenAI key is used for search embeddings (`text-embedding-3-small`), web search in PulseIQ, dictation, and meeting
and recording transcripts. After signing in, **Settings → AI Models** can switch any of them to another provider or to a
model you run yourself.

**Developing.** For hot reload, run the API (`local-dev/run-backend.sh`, port 5276) and the web app
(`cd frontend && npm run dev`, <https://localhost:7771>, with `VITE_API_ROOT=/local-api` and
`VITE_API_PROXY_TARGET=http://localhost:5276` in `frontend/.env.local`) on your machine, against the services in
`local-dev/services/docker-compose.yml` (credentials in `local-dev/.env.services`, which `local-dev/dev-env.sh` reads).

Then, once you are signed in:

4. Connect a warehouse under **Operations → Connections**, open a table, and generate its details. ValuePulse profiles
   the columns, classifies them and proposes descriptions. Columns that need a person's look are flagged for review.

5. Open the table's **Quality** tab and choose **Create quality report**. Pick the columns, accept the suggested checks,
   and set a schedule. Each run adds a report with its bottom line on top. For example (illustrative values):

   ```text
   aircraft quality checks · Every day at 06:00

   Bottom line   The fleet table is usable. One thing moved: the share of "maintenance"
                 status rose from 4% to 11% over the last runs.
   Checks        14 passed · 1 failed · 0 blocking
   Drift         status: shifting · seats: stable · delivery_date: stable
   ```

6. Try access as a business user. Create a role from the **Business user** template and assign a user to it. That user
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
| `setup.sh`, `deploy/` | One-command Docker setup (`compose.yml`), sample-database loader, and scripts for a VM on Azure, AWS or Google Cloud |
| `local-dev/` | Scripts for developing locally (API and web app on your machine) |
| `scripts/` | `import-workspace.sh`: copies a working folder into this repo, leaving out build output and replacing secrets |

## Tests

```bash
cd backend/ValuePulse.Backend.GroundTests && dotnet test
cd frontend && npm test            # vitest
cd frontend && npm run test:e2e    # Playwright
```

## Secrets

No secret belongs in this repository. Configuration files hold placeholders; real values go in environment variables,
`dotnet user-secrets` or Azure Key Vault. `setup.sh` generates its passwords and keys into `deploy/.env` and
`deploy/api.env`. Those, private keys (`*.pem`, `*.p8`), `local-dev/.env.anthropic` and `.env.local` files are
git-ignored. To bring in new work, use `scripts/import-workspace.sh`: it strips secrets and fails if any
secret-looking value is left.

## Technical architecture

How the pieces connect when you run valuepulse yourself (see [Software Components](#software-components) for versions
and ports).

```mermaid
flowchart LR
  subgraph Clients
    Browser["Web app<br/>Mithril + TSX · Vite<br/>PulseIQ · WorkIQ · CollabIQ · PulseBI<br/>Products · Explorer · DecisionIQ"]
    Companion["Companion<br/>browser extension"]
  end

  subgraph Core["valuepulse API (.NET 9)"]
    API["REST + SignalR hubs<br/>agents · access rules · audit"]
    Jobs["Hangfire<br/>scans · refreshes · syncs"]
  end

  subgraph State["App state"]
    PG[("PostgreSQL<br/>users · roles · grants<br/>products · jobs")]
    Arango[("ArangoDB<br/>ontology · lineage<br/>quality · boards")]
    Qdrant[("Qdrant<br/>embeddings")]
  end

  subgraph Services["Sidecar services"]
    Sqlglot["sqlglot service<br/>SQL parse · transpile"]
    Solver["DecisionIQ solver<br/>HiGHS · CBC · OR-Tools"]
    Engines["Trino · Spark · DuckDB<br/>Iceberg REST catalogs"]
    Collab["Mail · CalDAV · Jitsi<br/>CollabIQ"]
  end

  subgraph Yours["Your infrastructure"]
    Sources[("Databricks · Snowflake · BigQuery<br/>Postgres · MySQL · SQL Server · Oracle")]
    Storage[("S3 · Azure Data Lake · GCS<br/>WorkIQ files · recordings")]
    IdP["Google · Microsoft Entra · GitHub<br/>sign-in · directory sync"]
  end

  Models["AI models<br/>hosted APIs or self-hosted<br/>Ollama · LM Studio · vLLM"]

  Browser <-->|HTTPS · WebSocket| API
  Companion --> API
  API <--> PG
  API <--> Arango
  API <--> Qdrant
  Jobs --> PG
  API --> Jobs
  API --> Sqlglot
  API -->|Arrow| Solver
  API -->|compute pushdown| Sources
  API -->|credential vending| Engines
  Engines -->|Iceberg| Sources
  API <--> Storage
  API <--> Collab
  API <-->|OAuth · Graph · Admin SDK| IdP
  API <-->|prompts · embeddings| Models
```

- **Queries** run either inside the source (compute pushdown) or through Trino, Spark or DuckDB on the same Iceberg
  tables with short-lived, vended credentials, so data is not copied into valuepulse.
- **Files** created in WorkIQ, PulseIQ Work mode and CollabIQ recordings are written to your own object storage.
- **Every request** passes the same access rules (roles, teams, grants, product General access) and is written to the
  audit log; sign-in uses cookie sessions with two-step verification.
- **AI calls** go to the model you choose per feature; with a self-hosted model nothing leaves your network.

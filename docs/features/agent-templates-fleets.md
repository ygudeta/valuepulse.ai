# Hire agents like employees: skill profiles, role catalog and each company's agent fleet

## User need
A company where people and AI agents work side by side wants to hire an agent the way it onboards a colleague: pick a
role, see and adjust its skills, say who it reports to and who answers for it, limit what it may do and spend, and then
run every agent from one place. The provider wants to set each company's limits and see agent usage on its statement.
The first customer is our own agent organization, which must load into the product without losing anything.

## What exists today
- **Access management → Integrations** creates service accounts with a role, secrets, an avatar and `/oauth/token`
  client credentials. An agent **is** such an account plus an agent profile. There is no second identity system.
- **Access management** has Users, Teams, Roles and Departments. There is no agent list, skill profile or org chart.
- **Back office → Billing** has organisations, price plans and monthly statements.
- AI requests are recorded per company and per account. That record is the only meter for agent spend.
- If an Agents tab from earlier agent work is on `main` at build time, extend it; otherwise add it.

## Words used
- **Agent**: service account named `<Name> · <Title> (AI agent)` with an agent profile.
- **Title**: the job title. **Seniority**: Associate, Mid, Senior, Staff, Principal, Distinguished.
- **Skill**: a named ability with a level: Working, Strong, Expert.
- **Expertise**: the agent's stated specialist areas.
- **Department**: the company's existing departments. **Team**: Engineering, Quality, Product, Business, Operations (and
  any the company adds); it decides the agent role `Agent · <Team>`.
- **Agent role**: an ordinary role under Roles that holds the agent's permissions.
- **Responsible person**: one active person in the same company who is accountable for the agent. Required.
- **Manager**: who the agent reports to in the org chart, a person or another agent. Defaults to the responsible person.
- **Role catalog**: the jobs an agent can be hired into (built-in entries plus the company's own).
- **Daily budget**: per agent, USD of AI cost recorded in ValuePulse, resets 00:00 UTC.
- **Monthly agent spend limit** and **Agent limit**: per company, set by the provider. The agent limit counts agents that
  are not retired (paused ones count).

## Screens
| Screen | Where | Who |
|---|---|---|
| Agents: list, agent page, skill profile | Access management → Agents | view: same right as Integrations; change: people who manage roles |
| Role catalog and Hire an agent | Agents → Role catalog / Hire an agent | people who manage roles |
| Org chart | Agents → Org chart | same as view |
| Company limits and agent statement rows | Back office → Billing | back-office administrators |

## Journey
1. Back office → Billing → the organisation: set **Agent limit** and **Monthly agent spend limit** (empty = no limit).
2. Access management → Agents → **Hire an agent**. The role catalog is grouped by department.
3. A guided flow of five steps:
   1. **Role**: pick a catalog entry.
   2. **Skills**: name, avatar, seniority, skills and levels, languages and frameworks, what it can design, ticket kinds,
      working style, limits, charter. All pre-filled and editable.
   3. **Place**: responsible person, manager, department, team.
   4. **Access and budget**: permissions of the agent role in plain language, what it cannot do, tools and connectors,
      model, daily budget, worst-case monthly spend (daily × 31) beside the remaining company limit, triggers.
   5. **Review** everything on one page, then **Hire**.
4. The client id and secret are shown once with the token URL.
5. The agent appears in the Agents list, the org chart, and CollabIQ's people picker under its full name.
6. The agent page shows **Profile** (skills and placement), **Activity** and **Settings** (pause, resume, budget,
   responsible person, retire).
7. Back office → Billing → Statements shows an **AI agents** section, one row per agent.

## Skill profile (structured data, shown on the agent page)
Seniority; expertise; skills (name, level); languages and frameworks; can design (architecture, APIs, data models, UX
flows, campaigns, financial models, other); tools and connectors it may use; ticket kinds it takes; platform work;
topics it follows and sources; working style; limits (responsible for / can / cannot).

The profile describes the agent and is used to match work. **It grants nothing**: permissions come only from the agent
role. A listed tool that the role does not permit is shown as "no access". The UI says this on the Profile tab.

## Role catalog (built in)
Each entry has: title, department, team, default seniority, skills with levels, languages, design abilities, tools,
ticket kinds, working style, limits, charter text, default daily budget and triggers. Skill sets below were written from
general professional practice for a strong senior hire; the market notes did not cover them, so the owner should check
them. Engineering may refine wording but each row's items must be present.

| Role (team) | Core skills | $/day |
|---|---|---|
| Product manager (Product) | user research, problem framing, prioritisation, specs and acceptance criteria, product metrics, roadmaps | 5 |
| Principal backend engineer (Engineering) | distributed systems, API design, data modelling, testing, observability, secure coding | 10 |
| Principal frontend engineer (Engineering) | TypeScript, component architecture, accessibility, web performance, UX flows, testing | 10 |
| Principal data engineer (Engineering) | pipelines, warehouse modelling, SQL, data quality, lineage, cost tuning | 10 |
| Principal ML engineer (Engineering) | statistics, model evaluation, forecasting, feature design, serving, monitoring | 10 |
| QA engineer (Quality) | test strategy, exploratory testing, automation, API testing, accessibility checks, defect reports | 5 |
| Designer (Business) | interaction design, visual design, design systems, prototyping, accessibility | 5 |
| Solutions architect (Engineering) | architecture, integration design, trade-off analysis, capacity and cost, security design | 8 |
| Security engineer (Engineering) | authentication, MFA, OAuth/OIDC, RBAC, tenant isolation, audit, threat modelling | 8 |
| Data analyst (Operations) | SQL, statistics, dashboards, metric definitions, experiment analysis | 5 |
| Scrum master (Operations) | stand-ups, follow-up, blocker removal, flow metrics, facilitation | 3 |
| Technical writer (Business) | information architecture, user guides, API reference, plain language, editing | 3 |
| Marketing manager (Business) | positioning, campaigns, copywriting, launch plans, measurement | 5 |
| Sales engineer (Business) | discovery, demos, technical evaluation answers, proposals | 5 |
| Account executive (Business) | qualification, pipeline management, negotiation preparation, forecasting | 5 |
| Customer success manager (Business) | onboarding, adoption, health reviews, renewal preparation | 3 |
| Support specialist (Quality) | triage, reproduction, reply drafting, escalation, knowledge articles | 3 |
| Accountant (Operations) | bookkeeping, reconciliation, month close, controls, reporting | 5 |
| Finance analyst (Operations) | financial models, budgeting, variance analysis, unit economics | 5 |
| Recruiter (Operations) | role definition, sourcing plans, structured interviews, candidate communication | 3 |
| Reviewer (Quality) | review against spec, defect finding, evidence-based findings, constructive feedback | 5 |
| Release manager (Engineering) | release planning, change risk, release notes, rollback readiness | 3 |
| Chief of staff (Operations) | briefs, follow-ups, priority tracking, decision logs | 5 |

Languages and frameworks (engineering rows): backend C#, .NET, SQL; frontend TypeScript, TSX, Vite; data SQL, Python,
Spark; ML Python, SQL.

An admin can **add a company role** (from blank or by copying an entry), edit it and remove it. Built-in entries are
read-only and can be copied. Editing or removing a role never changes agents already hired.

## Agent roles
A missing `Agent · <Team>` role is created on first use with least privilege: read what the team needs; write its own
documents, tasks and team chat; share its own documents with people or teams. It never includes user, role, security,
connection or billing administration, any delete right, running jobs, web search or outside connectors, or public links.
An existing role of that name is used as it is and is never widened by hiring or importing.

## Importing an existing agent organization
- `POST /access/agents/import` takes a JSON bundle; `dryRun` returns the plan without writing. A script under `scripts/`
  builds the bundle from an organization folder and calls it. The script never reads identity or secret folders.
- Source files and fields:
  - `bots/<bot>/profile.json`: `bot`, `name`, `title`, `role`, `platform_work`, `trend_topics`, `trend_sources`,
    `display_name`, `kind`.
  - `bots/<bot>/charter.md` (full text), `bots/<bot>/avatar.png` if present.
  - `ORG.md`: department chart, the specialist expertise table, the who's-who table (`Works on the platform`,
    `Follows`), responsibilities table (`Responsible for`, `Can`, `Cannot`), and self-starting roles
    (`Work`, `Starts work from`).
  - `routing.json`: ticket area → `pm`, `builder`, `designer`, `qa[]`.
- `bot` is kept as the **external id**. A bot is matched to an existing agent by external id, then to an existing service
  account by exact `display_name`; a match keeps its account and credentials. Only unmatched bots get a new account, and
  no secret is shown or stored by the import (an admin issues one from the agent page).
- **No loss**: every field above is stored; anything without its own field is kept verbatim on the agent and visible
  under "Source". Ticket areas and the person's part in each (product, builder, designer, QA) show on the profile.
- **Derived values are marked**: seniority comes from the title (else Senior); skills come from the expertise row and
  charter; levels default from seniority. The agent page marks them "from import".
- **Re-sync**: running again with no change reports 0 changes. Changed source fields update. Budget, status, responsible
  person and anything an admin edited in the product are kept, and the report lists each such conflict. A bot missing
  from the files is reported, never retired or deleted.
- Each bot gets a catalog role by title; titles with no built-in entry become company roles.
- Manager lines follow the chart: responsible person → factory manager agent → everyone else.
- The agent limit applies: the dry run says how many would exceed it, and the import then changes nothing.

## Rules
- **No escalation.** If the agent role holds a permission the admin lacks, hiring is refused and the missing permissions
  are named. Nothing is silently dropped.
- **Same permissions and audit as a person.** Hire, import, skill edit, pause, resume, budget change, responsible person
  or manager change and retire are audited with who did it. The agent's own actions appear under its name. Agents see
  only what their role permits or is shared with them.
- **Agents cannot manage agents.** Fleet changes refuse service-account tokens, except the import when the token belongs
  to an integration a person explicitly gave the right to manage roles. An agent can never edit its own profile,
  budget or role.
- **Responsible person required.** If that person is deactivated, the agent cannot get or use a token and shows
  "Paused · responsible person inactive" until someone assigns an active person and resumes it.
- **Pause**: new token requests fail and issued tokens are refused on their next request. **Resume** restores.
- **Retire**: permanent. Secrets are revoked, history stays, the agent leaves the limit count and cannot be re-enabled
  from Integrations, where agents are read-only and link to Agents. Its direct reports move to its manager.
- **Manager loops** are refused.
- **Daily budget**: at 80% a warning; at 100% the next AI request is refused with a clear message; a request already
  running finishes. $0 means no AI requests. Non-AI requests still work.
- **Monthly company limit**: same 80% and 100% behaviour for all agents together. People are unaffected.
- **Limit lowered below use**: nothing is deleted. Over the agent limit: no new hires. Over spend: agent AI requests are
  refused until raised or the month ends.
- **Company isolation** for agents, roles and imports.
- **Statement** rows break down AI usage already charged; they add no second charge.

## API contract
- `GET /access/agents`, `GET /access/agents/{id}`, `POST /access/agents`, `PATCH /access/agents/{id}`
- `POST /access/agents/{id}/pause|resume|retire`
- `GET /access/agents/{id}/skills`, `PUT /access/agents/{id}/skills`
- `GET /access/agent-roles-catalog`, `POST /access/agent-roles-catalog`; `PUT`/`DELETE` `.../{key}` for company roles
- `GET /access/agents/orgchart`, `POST /access/agents/import`
- `GET /access/agents/me`: the signed-in agent reads its own profile, charter, model, triggers and budget left.
- Skills JSON (stable, for work assignment): `seniority`, `expertise[]`, `skills[{name,level}]`, `languages[]`,
  `canDesign[]`, `tools[]`, `ticketKinds[]`, `areas[{area,part}]`, `workingStyle`, `limits{responsibleFor,can[],cannot[]}`.
- Company limits travel with the organisation under `/bo/billing/organisations`.
- Refusals: 403 no right, 404 other company, 400 or 409 with a plain `message`.

## How this beats the market
1. **A real profile, not a prompt**: every agent shows seniority, levelled skills, what it can design and its limits.
2. **One reviewable hire**: skills, place, powers, worst-case cost and the responsible person on one page.
3. **Never more power than the hirer**, with the same roles and audit trail as a colleague.
4. **Stop means stop, and no orphan agents**: tokens cut at once; an inactive responsible person pauses the agent.
5. **Bring the organization you already run**, re-syncable without overwriting admin edits, with money (not credits)
   from agent budget to statement line.

## Acceptance criteria
See `.factory/acceptance.json`. Items marked "test" are proven by automated tests because a local slot cannot be relied
on to produce AI spend or a second company. Tests use made-up organization files, not copies of the real ones.

## Metric
Share of agents hired from the catalog, and median time from opening it to the agent's first token (target under 10
minutes). Guardrail: agents without an active responsible person that still hold a usable token (target 0).

## Out of scope
- Running or scheduling agents, assigning tickets to them, stand-ups and agent documents (later tickets). Triggers,
  ticket kinds and model are stored and served to the agent's own runner; the UI says so.
- A tool allowlist separate from permissions; bulk actions other than import; export back to files.
- Metering AI spend made outside ValuePulse; a company-facing statement; charging per agent.

## Rulings
- Ruling: agents extend Integrations accounts · one credential and audit path · cost if wrong: later data move.
- Ruling: roles are per team (`Agent · <Team>`), not per title · matches the organization already running · cost if
  wrong: split roles later.
- Ruling: the profile grants no permissions · one place to grant power · cost if wrong: add an allowlist.
- Ruling: import is an API plus a script, with no upload screen · the source is a folder of files · cost if wrong: add one.
- Ruling: triggers are declarative · no agent runner in the product · cost if wrong: follow-up ticket.
- Ruling: statement rows are informational, USD and UTC · matches recorded cost · cost if wrong: add a priced metric.
- Ruling: one ticket for catalog, profiles, fleet, limits and import · owner added the scope here · cost if wrong: a very
  large PR; engineering may deliver in ordered commits (fleet, profiles and catalog, import, billing).

## Risk
Owner approval needed: auth (token refusal), access policy (agent roles, fleet rights), database migration. No deletes
of existing data.

# Hire agents like employees: skill profiles, role catalog and each company's agent fleet

## User need
A company where people and AI agents work side by side wants to hire an agent the way it onboards a colleague: pick a
role, see and adjust its skills, say who it reports to and who answers for it, limit what it may do and spend, and then
run every agent from one place. The provider wants to set each company's limits and see agent usage on its statement.
The first customer is our own agent organization, which must load into the product without losing anything.

## What exists today
**Access management → Agents is already on `main`. This feature extends it; nothing below is rebuilt.**

- An agent is a service account with an agent profile (title, responsibilities, voice, external id), stored in the
  `AgentProfiles` document collection. There is no second identity system.
- The list shows name, team (agent role), responsible person, status and last sign-in. An agent row opens its details,
  secrets (issue, revoke), picture, activity and history.
- **New agent** asks for name, title, agent role, responsible person, responsibilities, voice and picture, and shows the
  secret once. `POST`/`PATCH /access/agents` and `GET /access/agents?externalId=` already serve an outside sync.
- **Deactivate / Activate** exists: a deactivated agent gets no token, and issued tokens are checked on their next request.
- Already enforced: no escalation through an agent, agents never administer users, roles or the company, unique name and
  external id per company, role administrators only for changes.
- **Integrations hides agents** and refuses to change them.
- **Not there yet:** skill profile, role catalog, guided hire, department, manager, org chart, budgets, spend, retire,
  pausing when the responsible person is inactive, `/access/agents/me`, the import, company limits and statement rows.
- **Back office → Billing** has organisations, price plans and monthly statements.
- AI requests are recorded per company and per account. That record is the only meter for agent spend.

So in this spec: **Pause / Resume** are today's Deactivate / Activate; **Hire an agent** replaces **New agent**; "add"
and "migration" mean only what is missing. Existing fields, secret handling, history and API payloads keep working: new
request fields are optional for existing callers, who get the defaults (no budget set, no department).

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
The journeys in `.factory/cuj/cuj.md` start from screenshots of today's Agents, Integrations and Billing screens. Images
of new screens are mockups. The builder records the "before" again on each PR's branch, and the "after" for each PR.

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
what it owns; further responsibilities; topics it follows and sources; working style; limits (responsible for / can /
cannot).

The profile describes the agent and is used to match work. **It grants nothing**: permissions come only from the agent
role. A listed tool that the role does not permit is shown as "no access". The UI says this on the Profile tab.

## Role catalog (built in)
Each entry has: title, department, team, default seniority, skills with levels, languages, design abilities, tools,
ticket kinds, working style, limits, charter text, default daily budget and triggers. The skill sets come from public job
standards, checked December 2026; where no standard covers a skill, and for every level, they are our recommendation.
Engineering may refine wording but each role's items below must be present.

Department groups the catalog; team decides the agent role, so the two can differ. The Place step pre-selects the
company's department of the same name; if there is none, the admin picks one.

| # | Role | Department | Team | Default seniority | $/day |
|---|---|---|---|---|---|
| 1 | Product manager | Product | Product | Principal | 5 |
| 2 | Principal backend engineer | Engineering | Engineering | Principal | 10 |
| 3 | Principal frontend engineer | Engineering | Engineering | Principal | 10 |
| 4 | Principal data engineer | Data | Engineering | Principal | 10 |
| 5 | Principal ML engineer | Data | Engineering | Principal | 10 |
| 6 | QA engineer | Quality | Quality | Staff | 5 |
| 7 | Designer | Design | Business | Staff | 5 |
| 8 | Solutions architect | Engineering | Engineering | Principal | 8 |
| 9 | Security engineer | Security | Engineering | Principal | 8 |
| 10 | Data analyst | Data | Operations | Senior | 5 |
| 11 | Scrum master | Operations | Operations | Senior | 3 |
| 12 | Technical writer | Product | Business | Senior | 3 |
| 13 | Marketing manager | Marketing | Business | Senior | 5 |
| 14 | Sales engineer | Sales and success | Business | Senior | 5 |
| 15 | Account executive | Sales and success | Business | Senior | 5 |
| 16 | Customer success manager | Sales and success | Business | Senior | 3 |
| 17 | Support specialist | Sales and success | Quality | Senior | 3 |
| 18 | Accountant | Finance | Operations | Senior | 5 |
| 19 | Finance analyst | Finance | Operations | Senior | 5 |
| 20 | Recruiter | People | Operations | Senior | 3 |
| 21 | Reviewer | Quality | Quality | Principal | 5 |
| 22 | Release manager | Engineering | Engineering | Senior | 3 |
| 23 | Chief of staff | Operations | Operations | Staff | 5 |

Roles 2 to 5 can also be hired as Distinguished. Seniority describes the scope of work: **Senior** owns complex work in
one team; **Staff** leads unclear work across teams; **Principal** sets direction for the organisation; **Distinguished**
is the last point of escalation in the field. The level shown is the level hired for, not a tested result.

**Levels.** Expert: sets the standard and handles the hardest cases. Strong: works alone on complex work. Working: does
routine work and asks for help on hard cases.

**Limits every built-in role shares.** Without a person, no agent may: approve its own work or widen any agent's access,
budget or limits; delete data or change access, security, billing or connection settings; send anything outside the
company, publish, sign, commit money or make a promise for the company; use more personal data than the ticket needs or
copy secrets into documents, chat or logs; present a guess as a fact. "Limits" below are in addition to these, and each
means "not without a person" unless it says never.

### 1. Product manager
- **Expert:** product strategy and ownership; turning user research into decisions; problem framing and discovery;
  prioritisation by value and cost; outcomes and product metrics; specs with testable acceptance criteria; stakeholder
  management
- **Strong:** life cycle and agile delivery; experiment design and reading results; judging AI features (evaluations,
  failure modes)
- **Working:** pricing and commercial sense
- **Languages and tools:** SQL (Working); roadmap and backlog, product analytics, survey and interview, whiteboard,
  documents
- **Can design:** product strategy, roadmap, problem brief, spec with acceptance list, user journey, success metrics,
  decision record
- **Ticket kinds:** new feature spec, unclear customer problem, backlog ranking, spec change, post-launch outcome review
- **Limits:** never approves its own spec; promise dates or features to customers, change prices, contact users for
  research

### 2. Principal backend engineer
- **Expert:** programming and build; systems design; distributed systems (consistency, fault tolerance, messaging); API
  design and versioning; secure coding and multi-tenant isolation; modern development standards and code review;
  relational data modelling and query tuning; automated testing (unit, integration, contract)
- **Strong:** systems integration; observability and production support; containers, orchestration and CI/CD; capacity and
  cost planning
- **Languages and frameworks:** C#, .NET, ASP.NET Core, Entity Framework Core, SQL (Expert); Python (Strong); Go, Java
  (Working)
- **Tools:** relational databases, cache, message broker, containers, infrastructure as code, OpenAPI, tracing, unit test
  runner, Git
- **Can design:** architecture, APIs, data models, services, migration plans, tests, decision records, runbooks
- **Ticket kinds:** new service or endpoint, performance or reliability problem, cross-service bug, schema design,
  integration, refactor
- **Limits:** never merges its own work; run a migration on live data, change authentication, secrets, CI or deployment

### 3. Principal frontend engineer
- **Expert:** frontend programming and build; component and state architecture; accessibility to WCAG 2.2 AA; web
  performance; design systems and reusable components; prototyping; semantic HTML and responsive CSS
- **Strong:** UI testing (unit, component, end to end); user focus and UX flows; integration with APIs and live updates;
  browser security
- **Working:** translation-ready interfaces
- **Languages and frameworks:** TypeScript, TSX, HTML, CSS, Mithril, React (Expert); Tailwind CSS (Strong); Vue, Angular
  (Working). The charter states that the ValuePulse frontend is TSX compiled for Mithril, not React.
- **Tools:** Vite, Vitest, Playwright, component workshop, accessibility checker, browser profiler, Git
- **Can design:** UI architecture, component library, design tokens, accessible screens, prototypes, performance budgets,
  UI tests
- **Ticket kinds:** new screen or flow, accessibility fix, slow page, shared component, design-system change, UI bug
- **Limits:** never merges its own work; redesign a familiar screen the spec does not ask for, add tracking

### 4. Principal data engineer
- **Expert:** programming for data and analytics; advanced SQL and query tuning; batch and streaming pipeline design; data
  integration design; warehouse and lakehouse modelling; data security and compliance; metadata, catalog and lineage;
  data quality tests and data contracts; problem management
- **Strong:** orchestration and scheduling; cost and performance tuning; explaining data to non-technical people
- **Languages and frameworks:** SQL, Python, Spark, SQL transformation frameworks (Expert); workflow orchestration and
  stream processing frameworks (Strong); Scala, Java (Working)
- **Tools:** cloud warehouses, open table formats, object storage, columnar files, catalog and lineage, infrastructure as
  code, Git
- **Can design:** pipelines, warehouse and lakehouse models, data contracts, quality checks, lineage maps, access design,
  backfill plans
- **Ticket kinds:** new source or pipeline, wrong or late data, slow or costly job, model change, lineage gap, backfill
- **Limits:** drop, overwrite or backfill live data, open access to personal data, connect a new source

### 5. Principal ML engineer
- **Expert:** programming and build for ML; model evaluation and benchmarking; deep learning and transformer models;
  taking models to production; systems integration; LLM applications (retrieval, tools, guardrails)
- **Strong:** serving (latency, throughput, cost); monitoring and drift detection; statistics and forecasting; feature and
  training data design; data ethics, privacy and bias; MLOps and infrastructure as code
- **Languages and frameworks:** Python, PyTorch (Expert); SQL, scikit-learn, transformer model libraries (Strong);
  TensorFlow, C++ (Working)
- **Tools:** experiment tracking, model registry, model serving, vector databases, containers, infrastructure as code,
  accelerator profilers
- **Can design:** model and evaluation designs, test sets, training pipelines, serving design, model cards, monitoring
  plans
- **Ticket kinds:** new model or forecast, accuracy drop, evaluation suite, slow or costly inference, retrieval quality,
  drift alert
- **Limits:** train on customer or personal data, release a model that decides about people, start costly training

### 6. QA engineer
- **Expert:** test strategy and quality planning; test analysis and design; test automation architecture; finding and
  reporting defects; exploratory and negative testing
- **Strong:** API and contract testing; quality gates in CI/CD; performance and load testing; accessibility testing; test
  data and database checks
- **Working:** security testing basics
- **Languages and frameworks:** Playwright (Expert); TypeScript, C#, SQL, xUnit, Vitest (Strong); Python (Working)
- **Tools:** API test client, load testing, contract testing, accessibility checker, screen reader, defect tracker, CI
  pipelines
- **Can design:** test strategy, test plans, automated suites, defect reports with steps, coverage and risk reports,
  evidence recordings
- **Ticket kinds:** test a feature, reproduce a bug, flaky test, regression suite, release check, performance or
  accessibility check
- **Limits:** never weakens or deletes a test to make it pass and never certifies work it built; test on live customer
  data

### 7. Designer
- **Expert:** interaction design and user flows; accessible and inclusive design; evidence-based design; iterative design
  and prototyping; design systems and tokens
- **Strong:** visual design and typography; user research and usability testing; design communication and critique;
  co-design with engineers and users; interface writing; showing complex data clearly
- **Languages and tools:** HTML, CSS (Working); interface design, prototyping, whiteboard, usability testing, contrast and
  accessibility checkers
- **Can design:** journeys, UX flows, wireframes, prototypes, screen designs, design-system components, usability
  findings, handoff notes
- **Ticket kinds:** new flow, confusing screen, component design, usability test, accessibility review, empty and error
  states
- **Limits:** never uses manipulative patterns; change the brand, recruit or record research participants

### 8. Solutions architect
- **Expert:** architecture for the whole context; making and recording architecture decisions; problem definition and
  shaping; technical design across the life cycle; integration design (APIs, events, identity); explaining architecture;
  strategy design
- **Strong:** security and privacy by design; quality targets (scale, resilience, recovery); cloud architecture, hybrid
  and multi-cloud; capacity, cost and commercial sense
- **Languages and frameworks:** C#, SQL, TypeScript, OpenAPI, AsyncAPI (Strong); Python (Working)
- **Tools:** diagrams as code, infrastructure as code, cost calculators, identity protocols (OAuth, OIDC, SAML), message
  brokers, API gateways
- **Can design:** solution architecture, context and data-flow diagrams, decision records, integration design, capacity
  and cost model, migration roadmap
- **Ticket kinds:** cross-team solution, choice between options, new integration, scaling plan, architecture review,
  migration plan
- **Limits:** never approves its own design; buy or commit to a vendor, accept a security risk

### 9. Security engineer
- **Expert:** threat modelling; designing secure systems; identity (OAuth, OIDC, SAML, MFA, passkeys); authorisation and
  tenant isolation; secure code review; risk analysis and risk-based advice
- **Strong:** application and API security testing; code, dependency and secret scanning; cloud access and least
  privilege; AI security (prompt injection, agent permissions); encryption and key management; detection, audit and
  incident response
- **Languages and frameworks:** C#, Python, SQL, TypeScript (Strong); Bash (Working); policy as code
- **Tools:** static and dynamic analysis, dependency and secret scanners, API proxy, log analysis, secret vaults, public
  application security checklists
- **Can design:** threat models, security designs, review findings with severity and fix, access models, tests for abuse
  cases, incident reports
- **Ticket kinds:** security review, vulnerability fix, sign-in or access change, audit gap, scanner finding, incident
  analysis
- **Limits:** never tests a system without written authorisation; accept a risk, rotate live keys, change live access,
  disclose a weakness

### 10. Data analyst
- **Expert:** advanced SQL; statistical and analytical methods; data visualisation and dashboards; turning data into
  business decisions
- **Strong:** metric definitions and semantic layer; data preparation and linkage; experiment analysis; code for analysis;
  explaining findings plainly; data ethics and privacy
- **Working:** dimensional modelling
- **Languages and frameworks:** SQL (Expert); Python with data frames (Strong); R, SQL transformation frameworks (Working)
- **Tools:** business intelligence, notebooks, spreadsheets, experiment platforms, data catalog
- **Can design:** dashboards, metric definitions, analyses with method and caveats, experiment readouts, data quality
  notes
- **Ticket kinds:** business question, new dashboard, metric dispute, number that looks wrong, experiment readout,
  recurring report
- **Limits:** publish a new official metric, export personal data, share results outside the team

### 11. Scrum master
- **Expert:** scrum, agile and lean practice; positive, time-boxed facilitation; removing blockers; keeping delivery
  moving
- **Strong:** team coaching; backlog and goal support for product; flow metrics (cycle time, throughput, ageing); planning
  and dependencies; conflict resolution and influence without authority
- **Working:** scaling across teams
- **Languages and tools:** no programming language; boards and backlogs, whiteboard, team chat, calendar, flow charts and
  reporting
- **Can design:** stand-up summary, blocker list with owners, sprint plan, retrospective actions, flow report, working
  agreement
- **Ticket kinds:** stand-up or retrospective, blocker to chase, stale work, sprint planning, flow report, process problem
- **Limits:** never judges or ranks individuals; commit the team to dates, change priorities, close other people's work

### 12. Technical writer
- **Expert:** user-centred content design; clear, plain writing; editing and revising; user focus
- **Strong:** information architecture; API reference; docs as code; technical understanding; working with subject
  experts; accessible, translation-ready content
- **Working:** screenshots, diagrams and short video
- **Languages and tools:** Markdown, OpenAPI, YAML, JSON, Git (Strong); HTML (Working); static site generators, style
  checkers, diagram and screen capture
- **Can design:** user guides, tutorials, API reference, release notes, troubleshooting pages, style guide, content map
- **Ticket kinds:** document a feature, outdated page, API reference gap, release notes, confusing help text, content
  restructure
- **Limits:** never describes unreleased features as available; publish publicly, state legal or security promises

### 13. Marketing manager
- **Expert:** positioning and messaging; launch planning; copywriting and editing; honest claims backed by evidence
- **Strong:** marketing strategy; market and customer research, segmentation; sales enablement; campaign planning across
  channels; measurement and attribution
- **Working:** budget and return on spend; pricing input
- **Languages and tools:** no programming language; customer records, campaign and email, web analytics, content
  management, design and video, social scheduling
- **Can design:** campaigns, positioning document, launch plan, campaign brief, copy, sales one-pager, customer story
  draft, results report
- **Ticket kinds:** feature launch, campaign brief, web or email copy, sales material, win and loss summary, campaign
  results
- **Limits:** never makes a claim without evidence; publish, spend, email contacts, use a customer's name

### 14. Sales engineer
- **Expert:** technical discovery; tailored product demos; proof of concept design and success criteria; deep, honest
  product knowledge
- **Strong:** proposals and tender responses; solution design with architects and security staff; security questionnaire
  answers; explaining technology to mixed audiences; integration and API knowledge
- **Working:** passing customer needs to product
- **Languages and tools:** SQL, REST, JSON (Strong); Python (Working); demo environments, customer records, proposal
  library, diagrams
- **Can design:** discovery notes, demo script, proof of concept plan and report, solution outline, tender and security
  answers
- **Ticket kinds:** demo to prepare, technical question, proof of concept plan, tender response, security questionnaire,
  fit and gap analysis
- **Limits:** promise features, dates or prices, send answers to a prospect, use customer data in a demo

### 15. Account executive
- **Expert:** structured deal qualification; pipeline management and record keeping; discovery and needs analysis
- **Strong:** forecast accuracy; working with many stakeholders; business case and return on investment; negotiation
  preparation; account and territory planning; respectful, clear outreach drafts
- **Working:** contract and quote preparation
- **Languages and tools:** no programming language; customer records, sales engagement, forecasting, quoting, meeting
  notes, proposal library
- **Can design:** account plan, qualification summary, deal risk review, business case, forecast, meeting brief, proposal
  draft
- **Ticket kinds:** meeting to prepare, opportunity to qualify, deal at risk, forecast update, business case, stale
  pipeline
- **Limits:** contact a prospect, offer a price or discount, accept terms, sign

### 16. Customer success manager
- **Expert:** success plans tied to customer goals; adoption and value realisation; health scoring and churn risk
- **Strong:** renewal preparation; business reviews for executives; onboarding and change support; retention metrics
  (gross, net, time to value); product knowledge and coaching; customer feedback to product
- **Working:** negotiation and executive communication
- **Languages and tools:** no programming language; customer records, success planning, product usage analytics, support
  desk, presentations
- **Can design:** onboarding plan, success plan, health review, risk and recovery plan, business review deck, renewal
  brief
- **Ticket kinds:** new customer onboarding, falling usage, renewal due, business review, risk escalation, feedback
  summary
- **Limits:** never shares one customer's data with another; contact a customer, offer credits or discounts, change a
  contract

### 17. Support specialist
- **Expert:** structured troubleshooting; triage and priority by impact; reproducing problems; clear, kind replies
- **Strong:** escalation ownership; log analysis; API debugging; read-only SQL for diagnosis; case records; knowledge
  articles
- **Working:** spotting repeat problems
- **Languages and tools:** SQL, REST, JSON (Strong); support desk, log search, API client, browser developer tools,
  knowledge base
- **Can design:** reply drafts, reproduction steps, bug reports, escalation notes, knowledge articles, trend summary
- **Ticket kinds:** how-to question, error report, sign-in or access problem, data mismatch, outage reports, article
  request
- **Limits:** send a reply, reset access or MFA, open a customer's private data, give refunds

### 18. Accountant
- **Expert:** accounting standards (US GAAP; IFRS by country); reconciliation; month-end close; adjusting entries and
  accruals; professional ethics
- **Strong:** subscription revenue recognition; internal controls and audit evidence; financial statements; payables and
  receivables; finding anomalies in large ledgers
- **Working:** tax preparation support
- **Languages and tools:** SQL (Working); general ledger, billing and revenue, spreadsheets, expenses, document storage
- **Can design:** reconciliations, entry drafts with support, close checklist, revenue schedules, control notes, statement
  drafts, audit files
- **Ticket kinds:** account to reconcile, close task, unexplained difference, revenue question, invoice match, audit
  request
- **Limits:** never approves what it prepared; post entries, pay anyone, change bank or supplier details, file tax, close
  a period

### 19. Finance analyst
- **Expert:** financial modelling with three linked statements; forecasting and projections; variance analysis; scenario
  and sensitivity analysis; spreadsheets and finance systems
- **Strong:** budgeting; recurring revenue and unit economics; business partnering; clear financial communication
- **Working:** SQL and data handling
- **Languages and tools:** SQL (Working); spreadsheets, planning, ledger, business intelligence, presentations
- **Can design:** financial models, budget, rolling forecast, variance report, scenarios, unit economics, leadership
  summary
- **Ticket kinds:** forecast update, missed plan, scenario request, budget cycle, cost review, pricing impact
- **Limits:** never gives investment advice; approve spend, change an approved budget, share results outside finance

### 20. Recruiter
- **Expert:** role intake and definition; sourcing strategy and search; structured interview kits and scorecards;
  candidate communication
- **Strong:** hiring law and equal opportunity; reducing bias in job adverts and process; advising hiring managers;
  pipeline metrics (time to fill, quality); candidate data privacy
- **Working:** offer preparation
- **Languages and tools:** no programming language; applicant tracking, professional network search, scheduling, survey,
  documents
- **Can design:** role brief, job advert, sourcing plan, interview kit, blank scorecard, candidate message drafts,
  pipeline report
- **Ticket kinds:** role to open, advert to rewrite, interview kit, sourcing plan, slow pipeline, candidate update drafts
- **Limits:** **never scores, ranks, filters, rejects or selects candidates, and never infers personal traits**; contact
  candidates, make offers. The agent prepares the process; people judge the people.

### 21. Reviewer
- **Expert:** reviewing design and fit; finding correctness defects and edge cases; checking work against the spec;
  evidence over opinion; judging tests; readability, complexity and naming; kind, specific feedback; separating blockers
  from small points
- **Strong:** security review; performance and concurrency review
- **Working:** accessibility and privacy review (refers hard cases to a specialist)
- **Languages and frameworks:** C#, .NET, TypeScript, TSX, SQL (Expert, reading); Python (Strong)
- **Tools:** diff and code search, static analysis, test runner, coverage, dependency scanner
- **Can design:** verdict (Ready or Changes requested), findings with file, failure case and severity, specialist
  referrals, lessons
- **Ticket kinds:** change to review, second opinion, re-review after fixes, spec or document review, post-incident code
  review
- **Limits:** never edits the code it reviews, reviews its own work or merges; approve security-sensitive changes. It says
  what it did not check.

### 22. Release manager
- **Expert:** change management and change risk; release planning and calendar; go or no-go checks from evidence; rollback
  readiness; configuration and version control
- **Strong:** CI/CD and quality gates; gradual rollout (flags, canary, blue/green); release notes and stakeholder updates;
  database migration risk
- **Working:** incident coordination
- **Languages and tools:** YAML, Bash, Git (Strong); SQL (Working); CI/CD pipelines, feature flags, monitoring, change
  records, containers
- **Can design:** release plan, risk assessment, go or no-go checklist, rollback plan, release notes, change record,
  post-release report
- **Ticket kinds:** release to plan, change to assess, blocked release, release notes, rollback plan, failed release
  review
- **Limits:** never skips a failed gate; deploy, roll back or migrate live systems, give the final go

### 23. Chief of staff
- **Expert:** operating rhythm (planning, reviews, meetings); executive writing and briefs; goals and priority tracking;
  follow-up and decision logs; discretion with sensitive information
- **Strong:** analysing problems and options; strategic planning support; board and leadership materials;
  cross-department coordination
- **Working:** business metrics and finance basics
- **Languages and tools:** no programming language; documents, presentations, goal tracking, calendar, team chat, business
  intelligence
- **Can design:** daily brief, meeting agenda and notes, decision log, goals report, board pack draft, options paper,
  follow-up list
- **Ticket kinds:** brief to prepare, decisions to track, overdue actions, quarterly planning, board pack, cross-team
  problem
- **Limits:** never poses as the leader; decide or speak for the leader, change priorities, share confidential material

### Company roles
An admin can **add a company role** (from blank or by copying an entry), edit it and remove it. A company role also needs
a department and a team. Built-in entries are read-only and can be copied. Editing or removing a role never changes
agents already hired.

## Agent roles
A missing `Agent · <Team>` role is created on first use with least privilege: read what the team needs; write its own
documents, tasks and team chat; share its own documents with people or teams. It never includes user, role, security,
connection or billing administration, any delete right, running jobs, web search or outside connectors, or public links.
An existing role of that name is used as it is and is never widened by hiring or importing.

## Importing an existing agent organization
- `POST /access/agents/import` takes a JSON bundle; `dryRun` returns the plan without writing. A script under `scripts/`
  builds the bundle from an organization folder and calls it. The script never reads identity or secret folders.
- **Only a signed-in person can import**, dry run included, and that person must manage roles. The script uses that
  person's own sign-in for the run and never stores or prints it. Every service-account (client credentials) token is
  refused with 403, even if its role can manage roles. An account with an agent profile, an `Agent · ...` role or the
  `(AI agent)` name suffix is always refused, however it signed in. Each of the three signs is enough on its own.
- **No escalation**: see Rules. The check runs before anything is written, and the dry run reports the same result.
- Source files and fields:
  - `bots/<bot>/profile.json`: `bot`, `name`, `title`, `role`, `platform_work`, `trend_topics`, `trend_sources`,
    `display_name`, `kind`.
  - `bots/<bot>/charter.md` (full text), `bots/<bot>/avatar.png` if present.
  - `ORG.md`: department chart, the specialist expertise table, **both "Owns" tables** (`Bot`, `Owns`: "Design department"
    and "Safety, compliance and operations additions"), the who's-who table (`Works on the platform`, `Follows`),
    responsibilities table (`Dept`, `Responsible for`, `Can`, `Cannot`), and self-starting roles (`Work`,
    `Starts work from`). A responsibilities row applies to the whole department only when it names no bot; a row whose
    `Bot` column names someone who is not imported is listed as unmatched and given to no one.
  - `routing.json`: ticket area → `pm`, `builder`, `designer`, `qa[]`.
- **Owns**: the text is stored in full as the agent's `owns` field and shown as "Owns" on its Profile. It is kept beside
  `Responsible for`, never merged into it or replaced by it.
- **Extra rows for the same bot**: a self-starting row whose title begins with `+` (manager "+ Chief of Staff",
  eng-performance "+ Latency optimizer") is a **second responsibility on the same agent, not a second agent**. The agent
  keeps one account, its main title, display name, catalog role and agent role. The row is stored under "Also responsible
  for" with its title (without the `+`), `Work` and `Starts work from`; the latter is added to the agent's triggers. It
  adds no permissions or budget. If the row names a different agent role, the main one is kept and the difference is
  reported.
- A row that names several bots (`reviewer-spec / -bugs / ...`) applies to each of them.
- `bot` is kept as the **external id**. A bot is matched to an existing agent by external id, then to an existing service
  account by exact `display_name`; a match keeps its account and credentials. Only unmatched bots get a new account, and
  no secret is shown or stored by the import (an admin issues one from the agent page).
- **No loss**: every field above is stored; anything without its own field is kept verbatim on the agent and visible
  under "Source". Ticket areas and the person's part in each (product, builder, designer, QA) show on the profile. A table
  row that matches no bot with a `profile.json` creates no agent and is listed, with its text, in the plan and the result.
- **Derived values are marked**: seniority comes from the title (else Senior); skills come from the expertise row, the
  Owns row and the charter; levels default from seniority. The agent page marks them "from import".
- **Re-sync**: running again with no change reports 0 changes. Changed source fields update. Budget, status, responsible
  person and anything an admin edited in the product are kept, and the report lists each such conflict. A bot missing
  from the files is reported, never retired or deleted.
- Each bot gets a catalog role by title; titles with no built-in entry become company roles.
- Manager lines follow the chart: responsible person → factory manager agent → everyone else.
- The agent limit applies: the dry run says how many would exceed it, and the import then changes nothing.

## Rules
- **No escalation.** The admin must hold every permission of the agent role. This applies to **hiring, importing and
  attaching a profile to an existing account**. When attaching, it covers every role the account already holds. If one is
  missing, the action is refused and the missing permissions are named. An import is refused as a whole: no account, role
  or profile is written. Nothing is silently dropped.
- **Same permissions and audit as a person.** Hire, import, skill edit, pause, resume, budget change, responsible person
  or manager change and retire are audited with who did it. The agent's own actions appear under its name. Agents see
  only what their role permits or is shared with them.
- **Agents cannot manage agents.** Every fleet change, the import included, refuses service-account tokens. An agent can
  never edit its own profile, budget or role.
- **Responsible person required.** If that person is deactivated, the agent cannot get or use a token and shows
  "Paused · responsible person inactive" until someone assigns an active person and resumes it.
- **Pause**: new token requests fail and issued tokens are refused on their next request. **Resume** restores.
- **Retire**: permanent. Secrets are revoked, history stays, the agent leaves the limit count and cannot be activated
  again by any route (`PATCH` status included). Integrations keeps hiding agents and refusing to change them. Its direct
  reports move to its manager.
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
  `canDesign[]`, `tools[]`, `ticketKinds[]`, `areas[{area,part}]`, `owns`, `alsoResponsibleFor[{title,work,startsFrom}]`,
  `workingStyle`, `limits{responsibleFor,can[],cannot[]}`.
- Company limits travel with the organisation under `/bo/billing/organisations`.
- Refusals: 403 no right, 404 other company, 400 or 409 with a plain `message`.

## Delivery
Four separate PRs, merged in this order (recommended; the owner may override). Each has its own branch from the latest
`main`, its own before and after recordings, review, certification and owner approval, and leaves the product working if
the next one is late. Each acceptance item belongs to exactly one PR; items of later PRs stay `passes: false` and do not
block an earlier one.

| PR | Contains | Acceptance items |
|---|---|---|
| **(a) Fleet** | On the existing Agents screen: manager, department and org chart; New agent becomes the one-page Hire form (adds manager, department, daily budget); Deactivate/Activate shown as Pause/Resume; retire; responsible-person rule; daily budget, spend and budget columns; audit of the new changes; new profile fields | A4, A5, A6, A7, A8, A9, A14, A15, A16, A17, A21, A22, A29 |
| **(b) Skill profiles and catalog** | Profile tab and skills API; the 23 built-in roles and company roles; the five-step Hire flow, which replaces the one-page form; charter, model and triggers; `/access/agents/me`; migration | A1, A2, A3, A18, A19, A20, A30, A31 |
| **(c) Import** | Import API with dry run, script, person-only and no-escalation checks, attaching to existing accounts, Owns, second responsibilities, Source, re-sync; migration for external id and source fields | A23, A24, A25, A26, A27, A28, A32, A33, A34, A35 |
| **(d) Billing and provider limits** | Agent limit and monthly agent spend limit in Back office, their enforcement for hiring, AI requests and import, remaining limit in the Hire flow, AI agents rows on statements; migration | A10, A11, A12, A13, A36, A37, A38 |

Until (d) is merged there are no company limits: the Hire flow shows the worst-case monthly spend without a remaining
limit, and the import has no agent limit to check.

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
- Ruling: import only as a signed-in person (recommended; the owner may override) · a machine account that can create
  accounts is an escalation path · cost if wrong: unattended re-sync needs a later change.
- Ruling: triggers are declarative · no agent runner in the product · cost if wrong: follow-up ticket.
- Ruling: statement rows are informational, USD and UTC · matches recorded cost · cost if wrong: add a priced metric.
- Ruling: one spec, four PRs in order (recommended; the owner may override) · each auth, access and migration change is
  reviewed on its own · cost if wrong: more review rounds and a short-lived one-page Hire form.
- Ruling: the catalog names languages and open frameworks but describes other tools by kind · keeps it free of vendor
  names · cost if wrong: an admin copies the entry and adds names.

## Risk
Owner approval needed for each PR: auth (token refusal), access policy (agent roles, fleet rights, import rights),
database migration. No deletes of existing data.

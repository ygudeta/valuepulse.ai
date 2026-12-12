# Agent templates and each company's agent fleet

## User need
A company admin wants to hire an AI colleague in one step, knowing beforehand what it may do and what it may cost, and
then to run all the company's agents from one place. The provider wants to set each company's limits and see agent
usage on its statement.

## What exists today
- **Access management → Integrations** already creates service accounts with a role, secrets, an avatar and
  `/oauth/token` client credentials. An agent **is** such an account plus an agent profile. No second identity system.
- **Back office → Billing** already has organisations, price plans and monthly statements.
- AI requests are already recorded per company and per account. That record is the only meter for agent spend.

## Words used
- **Agent**: service account named `<Name> · <Title> (AI agent)` with an agent profile.
- **Owner**: one active person in the same company who is accountable for the agent.
- **Daily budget**: per agent, USD, AI cost recorded in ValuePulse, resets 00:00 UTC.
- **Monthly agent spend limit**: per company, USD, all agents together, calendar month UTC, set by the provider.
- **Agent limit**: per company, number of agents that are not retired (paused agents count), set by the provider.

## Screens
| Screen | Where | Who |
|---|---|---|
| Agents (fleet list and agent panel) | Access management → Agents | view: same right as Integrations; change: people who manage roles |
| Hire an agent (gallery, then review) | Agents → Hire an agent | people who manage roles |
| Company limits | Back office → Billing → organisation | back-office administrators |
| Agent usage | Back office → Billing → Statements | back-office administrators |

## Journey
1. Back office → Billing → the organisation: set **Agent limit** and **Monthly agent spend limit** (empty = no limit). Save.
2. Access management → **Agents** → **Hire an agent**. The gallery shows seven templates.
3. Pick **Product manager**. One review page shows: name, title, avatar, owner (default: you), charter, permissions in
   plain language, tools those permissions open, model, daily budget, the most it can spend in a month (daily × 31)
   beside what is left of the company limit, and triggers. Everything except permissions can be edited here.
4. **Hire**. The agent appears in the list; its client id and secret are shown once with the token URL.
5. The list shows name, title, status, owner, budget used today of daily budget, spend this month and last activity.
6. Open the agent: **Pause**, **Resume**, change daily budget, change owner, or **Retire** (confirm).
7. Back office → Billing → Statements: the organisation's statement shows **AI agents** usage, one row per agent.

Expected at the end: the admin knows who each agent is, who answers for it, what it may do, what it spent and how to
stop it.

## Templates shipped
All use the company's standard model tier unless the admin picks another. Each template creates, on first use, an
agent role named `Agent · <Title>` that the company can later edit under Roles.

| Template | Access (mapped by engineering to existing permission keys, least privilege) | Daily budget | Triggers |
|---|---|---|---|
| Product manager | read data products and dashboards; read and write documents, tasks and team chat | $5 | mention, assignment |
| Engineer | read catalogue and data products; run queries the role allows; write documents, tasks, chat | $10 | assignment |
| QA | read catalogue, data products and dashboards; write tasks and chat | $5 | assignment |
| Reviewer | read catalogue, data products and documents; write chat | $5 | mention, assignment |
| Release manager | read documents and dashboards; write documents, tasks, chat | $3 | weekday schedule, mention |
| Support triage | read documents; write tasks and chat | $3 | assignment, mention |
| Chief of staff | read documents, tasks and dashboards; write documents, tasks, chat | $5 | weekday schedule, mention |

No template includes administration of users, roles, security settings, connections or billing, or any delete right.

## Rules
- **No escalation.** If the role holds a permission the hiring admin lacks, hiring is refused and the review page names
  the missing permissions. Nothing is silently dropped.
- **Same permissions and audit as a person.** Hire, pause, resume, budget change, owner change and retire are written
  to the audit log with who did it. The agent's own actions appear there under its name.
- **Owner required.** If the owner is deactivated, the agent cannot get or use a token and shows
  "Paused · owner inactive" until someone assigns an active owner and resumes it.
- **Pause**: new token requests fail and tokens already issued are refused on their next request. **Resume** restores.
- **Retire**: permanent. Secrets are revoked, history and audit stay, the agent no longer counts against the limit. It
  cannot be resumed here or through Integrations. Under Integrations, agents are read-only and link to Agents.
- **Daily budget**: at 80% the list shows a warning. At 100% the agent's next AI request is refused with a clear
  message; a request already running finishes (so spend can pass the budget by that one request). Other requests
  allowed by its role still work. A budget of $0 means no AI requests.
- **Monthly company limit**: same 80% warning and 100% stop, for all of the company's agents. People are unaffected.
- **Limit lowered below current use**: nothing is deleted or retired. Over the agent limit: no new hires. Over the
  spend limit: agent AI requests are refused until the limit is raised or the month ends.
- **Company isolation.** An admin sees and changes only their own company's agents.
- **Statement.** The agent rows are a breakdown of AI usage already on the statement. They add no second charge.

## API contract
- `GET /access/agents` (list, limits and month spend), `GET /access/agents/templates`
- `POST /access/agents` (template key plus edits), `PATCH /access/agents/{id}` (budget, owner, model, charter, triggers)
- `POST /access/agents/{id}/pause`, `/resume`, `/retire`
- `GET /access/agents/me`: the signed-in agent reads its own charter, model, triggers and budget left.
- Back office: company limits are read and written with the organisation in `/bo/billing/organisations`.
- Refusals: 403 no right, 404 other company's agent, 400 or 409 with a plain `message` for limit and rule refusals.

## How this beats the market
1. **One page before hiring**: what it can do, what it cannot, its worst-case monthly cost against what is left, and
   who answers for it.
2. **Never more power than the hirer**, with the same roles and audit trail as a colleague.
3. **Stop means stop**: pause and retire cut off tokens at once, and the panel says exactly what stopped.
4. **No orphan agents**: an active human owner is required, and an agent stops when its owner leaves.
5. **Money, not credits, end to end**: provider limits, agent budgets and the statement read one usage record.

## Acceptance criteria
Mirrors `.factory/acceptance.json`. "test" items are proven by automated tests because a local slot cannot be relied on
to produce AI spend or a second company.

## Metric
Share of agents hired from a template, and median time from opening the gallery to the agent's first token (target:
under 5 minutes). Guardrail: agents without an active owner that still hold a usable token (target: 0).

## Out of scope
- Running agents: ValuePulse does not execute or schedule them here. Charter, model and triggers are stored, shown and
  served to the agent's own runner; the UI says so beside Triggers.
- A per-agent tool allowlist separate from permissions; company-authored templates; bulk actions.
- Metering AI spend made outside ValuePulse with a model key of the agent's own.
- A company-facing statement page, and charging per agent.

## Rulings
- Ruling: agents extend Integrations accounts rather than a new identity · one credential and audit path · cost if wrong: a later data move.
- Ruling: tools follow from permissions · one place to grant power · cost if wrong: add an allowlist later.
- Ruling: triggers are declarative in this ticket · no agent runner exists in the product · cost if wrong: a follow-up ticket.
- Ruling: statement rows are informational · avoids double charging · cost if wrong: add a priced plan metric.
- Ruling: USD and UTC · matches the recorded AI cost · cost if wrong: add company currency and time zone.

## Risk
Owner approval needed: auth (token refusal), access policy (roles, fleet rights), database migration (agent profile,
company limits, statement rows). No deletes of existing data.

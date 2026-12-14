# Agents: identity, team and responsibilities for AI agents

## User need
An admin of a company where people and AI agents work side by side needs to onboard each agent like a colleague, with its own credentials and least access, and to see who answers for it. Colleagues need to know what an agent is for and whom to ask.

## Words
- **Agent**: an account of kind `service` whose name ends with `(AI agent)`. Every other service account is an **integration**.
- **Agent role (team)**: a company role whose name starts with `Agent · `.
- **Responsible person**: an active person of the same company.

## Journey
1. Access management → **Agents** (new area, `/access/agents`).
2. **New agent**: Name `Nova`, Title `Release Notes Writer`, Team `Agent · Business`, Responsible person, Responsibilities, Voice, optional picture. **Create agent**.
3. The client id, secret and a `/oauth/token` example are shown once. **I have copied it** closes them for good.
4. The agent signs in: `POST /oauth/token` with `grant_type=client_credentials`.
5. The Agents list shows `Nova · Release Notes Writer (AI agent)` with team, responsible person, status and last sign-in. Its detail shows responsibilities, access, secrets and activity.
6. In CollabIQ, a new message to `Nova` finds the agent, labelled **AI agent**, with a card: team, responsibilities, responsible person.

Expected at the end: one agent, visible to admins and colleagues, signing in as itself, with a named person answering for it.

## Behaviour

### Agents area
- Lists all agents, including ones that already exist (empty title, responsibilities and voice; "Needs a responsible person" when there is none).
- Name is composed as `<name> · <title> (AI agent)`. Existing names are not rewritten unless edited.
- Team offers agent roles only. With no agent role, the form says so and links to Roles.
- Responsible person is required on create. When that person is no longer active, the agent is flagged "Needs a responsible person" until another is chosen. It is not paused or silently reassigned.
- Voice: None, `af_heart`, `am_michael`, `bf_emma`, `bm_george`, shown with readable names. It is a stored preference for tools that narrate.
- Picture: same rules as integration pictures (PNG or JPEG, up to 256 KB, checked on the bytes).
- **New secret** rotates: the new one is shown once and the old one keeps working until revoked.
- **Deactivate**: no new tokens, and tokens already issued are refused on their next request. Profile, secrets list and activity are kept. **Activate** reverses it. Agents are not deleted from this area.
- **Activity**: newest first, in plain words with time and actor: created, updated, secret issued or revoked, signed in, sign-in refused (with reason), deactivated, activated, picture changed. Never a secret or token.
- Labels, keyboard use and screen-reader names work for every control; status is text, not colour alone. New strings are translatable.

### Separation from integrations
- Integrations lists no agents. Creating or renaming an integration to a name ending `(AI agent)` is refused and points to Agents.

### Least privilege (enforced by the server)
- An agent can hold only an agent role, and only one with no administration, user management or role management permission.
- A person cannot be given an agent role.
- Viewing and changing agents needs the same permissions as integrations today; a caller can never give an agent a permission they lack. Every query is limited to the caller's company.

### Directory API (for an external agent factory)
| Call | Body / query | Result |
|---|---|---|
| `GET /access/agents` | `externalId` (optional) | `{ agents: [...], canEdit, tokenUrl }` |
| `GET /access/agents/{id}` | | agent plus `activity` |
| `POST /access/agents` | `name, title, roleId, responsibleUserId, responsibilities?, voice?, externalId?, secretDays?` | `{ agent, secret }` |
| `PATCH /access/agents/{id}` | any of the fields above, `status: active\|inactive` | agent |

- Agent fields: `id, clientId, name, shortName, title, role, responsible, needsResponsible, responsibilities, voice, externalId, image, status, createdAt, lastUsedAt, secrets` (label, hint, dates, state).
- `externalId` is unique per company. A `POST` repeating an `externalId` or an existing agent name returns 409 with the existing `id` and no secret, so a sync can run again safely.
- A secret value appears only in the response that issues it.
- Picture and secret rotation use `/access/agents/{id}/avatar` and `/access/agents/{id}/secrets`, matching integrations.
- The factory signs in as an integration whose role can manage roles. Agents themselves never can.

### CollabIQ
- Active agents appear in the people search for a new message, labelled **AI agent**, with the card above and **Message <responsible person>**.
- Agents are not added to channels or "everyone" automatically. Integrations and deactivated agents do not appear.

## Acceptance criteria
`.factory/acceptance.json` (A1–A12).

## How this beats the market
1. **One screen, one colleague**: identity, team, owner, duties, picture, voice and credentials in one form, ending with a ready sign-in example.
2. **Colleagues see who answers**: the CollabIQ card shows what the agent is for and the responsible person, one click away.
3. **No quietly unowned agents**: a responsible person is required, and a departure is flagged where admins look.
4. **Access and history in plain words**: what it can and cannot do, next to a readable timeline.
5. **Safe to sync**: external IDs make repeat runs harmless, secrets never come back, and the same guard rails apply to the API and the screen.

## Metric
Share of active agents with an active responsible person and written responsibilities (target 100%).

## Out of scope
Deleting agents; automatic pause or successor when a person leaves; agents in people's sign-in; key-pair or federated credentials; per-agent permissions beyond the role; playing voices in the app; agents in meetings or mail; creating agent roles; bulk import.

## Risk (owner approval needed)
- Auth and access: `/oauth/token` behaviour for deactivated accounts, role assignment rules, new endpoints.
- **Database migration**: title, responsibilities, voice and external ID have no home today. Add one new additive table (agent profile, keyed by user id); change no existing migration. The builder records a Ruling.
- Secrets: issue and rotate. No new CI, deployment or settings changes. No deletes.
- Compatibility: integrations calls that create or list agents change behaviour (see Separation). The external factory must move to `/access/agents`.

## Evidence notes
- App slot 20 did not start while this spec was written (its database was missing). The screenshot of the existing screen in the CUJ comes from the last merged ticket's recording; nothing was verified live.
- Market research: read from the local note for this ticket.

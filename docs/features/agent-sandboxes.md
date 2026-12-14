# Agent sandboxes: a computer of its own for every agent task

Status: amended by the owner on 2026-12-13. Database copies and private repository sign-in moved to a follow-up ticket (see [Follow-up](#follow-up-sandbox-databases-and-private-repositories)). Ticket W15.

## Depends on
| Ticket | What this ticket takes from it | Until it is on `main` |
|---|---|---|
| W1 agent identity | The agents: service accounts with their own role and `/oauth/token` credential | Agent accounts already exist |
| W16 skill profiles, role catalog, import | Nothing is required. When present, the agent's title, department, external id and responsible person are shown | The agent's name, and the owner recorded on its account |

**The organisation's data model and importer belong to W16. W15 does not build them.** W15 does two things for the agent organisation: it runs sandboxes for agents identified by W1, and it reproduces the factory's per-ticket setup as the reference behaviour of a local sandbox.

## User need
AI agents that build and test software need an isolated computer per task, not a shared laptop. An admin needs to decide where those computers run and how much they may use. A person responsible for an agent needs to see what it did there.

An **agent** is an account of kind service whose name ends with `(AI agent)`, holds an `Agent · <team>` role and signs in with its own credentials at `/oauth/token`.

## Where we are today
- Admins manage people, teams, departments, roles, agents, integrations and the audit log under `/access`.
- The audit log already filters by actor (including one agent) and shows each row's result: success, denied or failed. Sandbox events use the same columns and results.
- There is no sandbox feature.
- The company's agent organisation works from files: one git worktree and branch, one app copy on its own ports and its own databases per ticket, one recording at a time, with a memory guard. That is the reference behaviour for a local sandbox.

## How this beats the market
1. **The agent is a colleague, not a borrowed login.** Every sandbox action is checked against the agent's own account and role, for a named task.
2. **Every command is on the company record**: agent, task, requester, exit code and duration, secrets masked, refusals included.
3. **One admin view** with agent, task, age, CPU, memory, time left and a stop button that asks for a reason and tells the agent.
4. **Fair limits per agent and per company**, checked before start. A refusal names the limit, current use and whom to ask.
5. **Nothing is lost and nothing lingers**: files, unsaved changes and recordings are saved to the task, then the container is removed and that is recorded.

## Design

### Screens
| Where | What |
|---|---|
| `/sandboxes` | Running (default), History, Hosts, Templates, Quotas |
| `/sandboxes/<id>` | State, branch, commands, files, recordings, Stop |
| `/access/agents`, `/access/roles` | Existing: agent accounts, and giving their role the sandbox permission |

Two new permissions, given through roles: **Manage sandboxes** (hosts, templates, quotas, see and stop all) and **Use sandboxes** (request and use own). Agents get neither by default. **Manage sandboxes** cannot be granted to an agent account.

### Who can see a sandbox
The agent that owns it, that agent's responsible person, and people with Manage sandboxes. Everyone else gets "not found" for the sandbox, its commands, files and recordings. An agent never sees another agent's sandbox. Only the owning agent can run commands.

### Providers
The server talks to every host through one provider interface: test connection, report capacity, create, run command, copy files in and out, read CPU/memory/disk, record, stop, destroy, list. Each provider declares what it can enforce.

| Provider | This release |
|---|---|
| Local Docker | Built and tested |
| Remote Docker, Kubernetes, AWS, Azure, GCP | Listed as **Not configured**; cannot be added or selected |

Cloud providers will take their credentials from the vault (ticket W14); a host record holds only a reference, never the secret. Quotas and spend are computed above the provider, so they apply to every provider. A host has a rate per hour (local default 0); spend is rate × sandbox hours.

### Templates
Name, host, image (a pinned tag or digest; `latest` is refused), CPU, memory, disk, network policy, idle timeout, time limit, repository (public, `https`), default branch, setup commands, app processes (each with a name, start command, port and health check, so an API and a web app run side by side), paths to save on release.

### Request and lifecycle
- `POST /api/sandboxes` with `{ template, task: { key, title } }`.
- States: Starting → Ready → Stopping → Removed, or Failed with the step and reason. While starting, the current step is shown: Checking out, Setup, Starting app. Ready means the repository is checked out on the task branch `agent/<agent>/<task key>` (`<agent>` is the external id when W16 provides one, otherwise a slug of the agent's name), every app process passes its health check, and a headless browser and screen recorder work.
- One live sandbox per agent and task: asking again returns the same one.
- Commands: `POST /api/sandboxes/{id}/commands` returns exit code and output (capped at 1 MB, marked when cut). Files and recordings: list, upload, download; recording start and stop.
- Release: `DELETE /api/sandboxes/{id}`.
- **Before any removal** (release, idle, time limit, admin stop, over disk) the server saves the template's paths, recordings and a patch of uncommitted and unpushed changes. If saving fails, the container is stopped but kept, and marked "Needs attention". An admin can then discard it; this asks for confirmation, because unsaved work is lost, and is audited.
- Idle means no command running and no API call for the template's timeout. The agent sees `stopsAt` and `stopReason` on the sandbox, and the Running list shows the time left.
- After a server restart, live sandboxes stay listed and usable. Records are squared with the host: a sandbox whose container is gone shows Removed with that reason, and containers nothing accounts for are removed.

### Isolation rules
- No privileged mode, no host socket, no host folders, non-root user, extra capabilities dropped, no privilege escalation, process limit.
- CPU and memory limits set on the container. Where the host cannot enforce disk size, usage is measured and the sandbox is stopped when over; the host page says which applies.
- Each sandbox has its own network. It cannot reach other sandboxes, the host, ValuePulse services or cloud metadata addresses, only the policy's allowed hosts.
- Network policy: **None**, **Allow list** (default) or **Open**. It applies from the first setup command.
- The server's access to the local container engine is highly privileged, so it is off unless switched on in server settings, and only the provider uses it.
- Containers share the host's kernel. The Hosts page says so: do not run untrusted third-party code on a shared host.
- Agents cannot push from a sandbox. Their changes leave as files and the patch saved on release.

### Quotas
Per company, per agent (default and override): sandboxes at once, CPU, memory, hours per month, spend per month. Checked and reserved in one step so parallel requests cannot overshoot. Only live sandboxes count against "at once", CPU and memory. Lowering a quota does not stop running sandboxes. The local host also refuses to start when its free memory is below the template's need (memory guard), and allows one screen recording at a time per host; the next one waits.

### Audit
Request, refusal, start, command, file transfer, recording, release, stop and host/template/quota change are written to the existing audit log, with agent, task and requester. The command row is written before the command runs; if it cannot be written, the command does not run. Values that look like keys or passwords are masked in the command text and output.

### The agent organisation as first customer
The organisation's bots already exist as agent accounts, with `Agent · <team>` roles and their own credentials. Giving a role **Use sandboxes** is all they need: no new accounts, no edits to their files.

| Factory per-ticket setup | Sandbox |
|---|---|
| own git worktree and branch | own checkout on a branch per task |
| own app copy (API and web) on its own ports | own container and network, one process per app part |
| own PostgreSQL and ArangoDB copies of the dev database | follow-up ticket |
| one recording at a time | one recording per host, others wait |
| memory guard | host refuses to start without enough free memory |

Titles, departments, expertise, the org chart and the import come from W16 (see Depends on). Until then the responsible person is the one recorded on the agent's account.

## Journey
1. Admin: `/sandboxes` → Hosts → Add host (Local Docker) → Templates → New template → Quotas. `/access/roles`: give the agent's role **Use sandboxes**.
2. Agent: signs in at `/oauth/token`, `POST /api/sandboxes` for its task, runs commands, records, collects files, releases.
3. Person: watches under Running, can Stop with a reason, then reads History, the sandbox page and `/access/audit`.
4. A second person without access sees no data.

Expected at the end: the work is saved to the task, the container is gone, every command is in the audit log.

## Acceptance criteria
Mirrors `.factory/acceptance.json` as amended by the owner: A1–A23 and A25–A28. A24 and A29–A38 belong to the follow-up ticket.

## Metric
Share of agent tickets whose build and recording ran in a sandbox; zero sandboxes left 10 minutes after removal; refusals by quota per week; median time from request to Ready.

## Out of scope
Building any provider other than local Docker; the vault itself (W14); interactive terminal or taking over a sandbox; MCP tools for sandboxes; changing the factory's own tools; the organisation's data model, skill profiles, role catalog, org chart and import (W16); pushing from a sandbox; automatic retention and size limits for saved files (they are kept until a follow-up adds this); assigning work, stand-ups and agent documents (other tickets); building images from the UI; snapshots and resume.

## Follow-up: sandbox databases and private repositories
Owner decision, 2026-12-13: none of this is part of W15. It adds stored credentials and copies of company data, so it gets its own approval and security review. Until then a sandbox starts with no database, only public repositories check out, and agents that need data cannot use a sandbox. Delivered as two changes: database sources and copies, then repository sign-in. Acceptance: A24 and A29–A38, plus the database and credential parts trimmed from A3, A9, A13, A14, A20 and A25.

### Databases
Every sandbox gets its own databases, with their own names and logins, on a shared **sandbox** database server, never on the application's own database server. The sandbox gets only its own connection strings. Databases and logins are dropped on removal; a failed drop is retried and shown. A sandbox cannot reach the source database or another sandbox's databases. The copy step is a new start state, "Copying databases", and templates and the sandbox page gain database settings. Hosts gain Database sources.

**What they start from** is a template setting, per database:

| Setting | Result |
|---|---|
| **Copy of a source** (default) | PostgreSQL: schemas, tables, rows, views, indexes, sequences and extensions. ArangoDB: collections, rows, indexes, views, analyzers and **named graphs** |
| **Empty** | A new database with nothing in it, for example a job queue |

- **Sources** are registered by an admin: name, PostgreSQL and ArangoDB connection with a read-only login, stored encrypted. One is the default: the company's dev database. A template may pick another.
- **Create empty**: a template can list large history tables and collections (for example query history). They exist in the copy with their structure and no rows.
- The server makes the copy before the app starts. The sandbox never receives the source's address or login, and nothing done in a sandbox changes the source.
- The copy is checked against the source: every table, collection and named graph must be present. The sandbox page shows the source and these counts. If one is missing, the copy fails or the sandbox database server lacks disk, the sandbox is Failed at "Copying databases" with the reason, and no database is left behind.
- **A copy holds whatever the source holds**, and every agent that can use the template can read it. The source form says so and asks the admin to confirm that it holds no customer data. A production installation refuses its own application database as a source. The application's encryption keys are never given to a sandbox, so secrets stored encrypted in the source stay unreadable. App features that need those secrets do not work in a sandbox, and the sandbox page says so.
- With network policy **Open**, an agent can send a copy's contents anywhere. The template form warns when Open is combined with a copied database.

### Repository sign-in
A private repository is checked out with a **read-only** credential limited to that repository.

- **With the vault (W14):** the server asks the vault for a credential for this sandbox only. It expires no later than the sandbox's time limit and is revoked when the sandbox ends for any reason. A failed revocation is retried and shown.
- **Until W14 is on `main`:** a company admin registers a deploy credential for the repository on the host, under Hosts › Repository access. It is stored encrypted and can be replaced or removed, never read back. Test checks that it can read, and refuses one that can write.
- **Same handling for both.** The credential is handed to the checkout step in memory and is gone before setup, agent commands or recording can start. It is never in the image, environment, command line, files, repository settings, output, logs, audit rows or recordings. The audit log records that a credential was issued, used or revoked, without its value.
- The checkout step reaches only the repository's address, whatever the network policy.

### Also proposed for the follow-up
- Ruling: linking a sandbox to a work item (`task.workItemId`, which must be one the agent can see) is not built; a request that carries it is refused · no acceptance item covers it · a task is identified only by the key and title the agent gives. The owner has not yet accepted this one.

## Verified on a real engine (2026-12-13)
On local Docker with the base image: checkout and task branch, two app processes, allow list and None networks, no route from one sandbox to another or to the ValuePulse API, headless browser and recording (with a second one waiting), release, admin stop, quota refusal, idle stop, time limit, audit, a server restart, a container removed by hand, and the views of the responsible person and of a person without access. Not exercised there: the Open network, the disk limit and Docker hosts other than this one.

## Risk
Owner approval needed: new permissions and access rules, stored host records, server settings, database tables, control of the local container engine.

## Rulings
- Ruling: the technology and provider names the owner listed (Docker, Kubernetes, AWS, Azure, GCP, PostgreSQL, ArangoDB) appear where a user must pick them; no competing product is named anywhere · a provider cannot be chosen without its name · rename the labels.
- Ruling: local Docker only is built; remote Docker and Kubernetes also show "Not configured" · the added scope says to build and test only the local provider · a remote endpoint waits for a follow-up.
- Ruling (follow-up): a production installation's own application database is refused as a copy source · agents would read the copy outside the product's access rules · a company that wants production-like data must register a separate, cleaned database.
- Ruling: sandboxes do not push to the repository · agents hand over a patch until a later ticket adds a push step.

### Build
- Ruling: the sandbox tables are created (only added, never altered, except two nullable recording columns) on first use, and only when `Sandboxes:LocalDocker:Enabled` is true · builders may not add migrations, and the feature is off by default · the owner may prefer a migration; later column changes will need one anyway.
- Ruling: the server clones the repository and copies it into the container · it lets checkout work with no container network · a very large repository uses server disk during start.
- Ruling: the screens' text is in English in the page, not in the locale files · first round · translation needed before release.

### After the first review
- Ruling: a company administrator may give the two sandbox permissions to a role or person although no role holds them yet; holding them still takes a role that has them · builders may not add a backfill migration, and without this nobody could set the feature up · an administrator can give themselves Manage sandboxes. **Owner approval needed** (access rule).
- Ruling: Allow list and Open go through one proxy container per sandbox. The sandbox is on an internal network with no gateway on the host (Docker Engine 28 or newer, otherwise refused). The proxy refuses every address that is not public; on an Allow list it also refuses unnamed hosts and ports other than 80 and 443 · spec isolation rules · a tool that ignores the proxy settings cannot reach the network.
- Ruling: sandbox images are built from the base image in `deploy/sandbox` (git, headless browser, virtual screen, recorder, proxy). The server runs only images an operator lists in `Sandboxes:LocalDocker:AllowedImages` (default `valuepulse/sandbox:*`) · any other image on the shared engine could otherwise be read by a company · an operator must add each project image.
- Ruling: a recording is of the virtual screen (display `:99`), at most 60 MB; one per host, others wait · the agent may drive the browser any way it likes · terminal output is not in the video.
- Ruling: the free-memory check reads the engine host's available memory through a short container of the base image, and refuses when it cannot be read · the spec's memory guard · each request takes a few seconds longer.
- Ruling: quota, memory and recording-turn decisions take a database lock, so they hold across server instances.
- Ruling: the recording state is two more columns on the sandbox table · an installation that switched the feature on from an earlier build of this branch gets them added on first use.

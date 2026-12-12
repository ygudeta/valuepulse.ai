# Agent sandboxes: a computer of its own for every agent task

Status: awaiting owner approval. Ticket W15.

## User need
AI agents that build and test software need an isolated computer per task, not a shared laptop. An admin needs to decide where those computers run and how much they may use. A person responsible for an agent needs to see what it did there.

An **agent** is an account of kind service whose name ends with `(AI agent)`, holds an `Agent · <team>` role and signs in with its own credentials at `/oauth/token`.

## Where we are today
- Admins manage people, teams, departments, roles, integrations and the audit log under `/access`.
- There is no sandbox feature. User records carry no manager, title, seniority, expertise or responsible person.
- The company's agent organisation works from files: one git worktree and branch, one app copy on its own ports and its own databases per ticket, one recording at a time, with a memory guard. That is the reference behaviour for a local sandbox.

## How this beats the market
1. **The agent is a colleague, not a borrowed login.** Every sandbox action is checked against the agent's own account and role, for a named task.
2. **Every command is on the company record**: agent, task, requester, exit code and duration, secrets masked, refusals included.
3. **One admin view** with agent, task, age, CPU, memory, time left and a stop button that asks for a reason and tells the agent.
4. **Fair limits per agent and per company**, checked before start. A refusal names the limit, current use and whom to ask.
5. **Nothing is lost and nothing lingers**: files, unsaved changes and recordings are saved to the task, then the container and its databases are removed and that is recorded.

## Design

### Screens
| Where | What |
|---|---|
| `/sandboxes` | Running (default), History, Hosts, Templates, Quotas |
| `/sandboxes/<id>` | State, branch, app health, databases, commands, files, recordings, Stop |
| `/access/integrations`, `/access/roles` | Existing: agent accounts, and giving their role the sandbox permission |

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
Name, host, image (a pinned tag or digest; `latest` is refused), CPU, memory, disk, network policy, idle timeout, time limit, repository, default branch, setup commands, app start command, app port and health check, databases, paths to save on release.

### Request and lifecycle
- `POST /api/sandboxes` with `{ template, task: { key, title, workItemId? } }`. A work item id must be one the agent can see.
- States: Starting → Ready → Stopping → Removed, or Failed with the step and reason. Ready means the repository is checked out on the task branch `agent/<agent external id>/<task key>`, the app passes its health check, and a headless browser and screen recorder work.
- One live sandbox per agent and task: asking again returns the same one.
- Commands: `POST /api/sandboxes/{id}/commands` returns exit code and output (capped at 1 MB, marked when cut). Files and recordings: list, upload, download; recording start and stop.
- Release: `DELETE /api/sandboxes/{id}`.
- **Before any removal** (release, idle, time limit, admin stop, over disk) the server saves the template's paths, recordings and a patch of uncommitted and unpushed changes. If saving fails, the container is stopped but kept, and marked "Needs attention". An admin can then discard it.
- Idle means no command running and no API call for the template's timeout. The agent sees `stopsAt` and `stopReason` on the sandbox, and the Running list shows the time left.
- After a server restart, sandboxes are reconciled with the host: orphans are removed and recorded.

### Databases
Each database named by the template is created as a new database with its own login on a shared **sandbox** database server, never on the application's own database server. The sandbox gets only its own connection strings. Database and login are dropped on removal; a failed drop is retried and shown.

### Isolation rules
- No privileged mode, no host socket, no host folders, non-root user, extra capabilities dropped, no privilege escalation, process limit.
- CPU and memory limits set on the container. Where the host cannot enforce disk size, usage is measured and the sandbox is stopped when over; the host page says which applies.
- Each sandbox has its own network. It cannot reach other sandboxes, the host, ValuePulse services or cloud metadata addresses, except its own databases and the policy's allowed hosts.
- Network policy: **None**, **Allow list** (default) or **Open**. It applies from the first setup command.
- The server's access to the local container engine is highly privileged, so it is off unless switched on in server settings, and only the provider uses it.
- Containers share the host's kernel. The Hosts page says so: do not run untrusted third-party code on a shared host.

### Quotas
Per company, per agent (default and override): sandboxes at once, CPU, memory, hours per month, spend per month. Checked and reserved in one step so parallel requests cannot overshoot. Only live sandboxes count against "at once", CPU and memory. Lowering a quota does not stop running sandboxes. The local host also refuses to start when its free memory is below the template's need (memory guard), and allows one screen recording at a time per host; the next one waits.

### Audit
Request, refusal, start, command, file transfer, recording, release, stop, host/template/quota change and import are written to the existing audit log, with agent, task and requester. The command row is written before the command runs; if it cannot be written, the command does not run. Secrets the server issued, and values that look like keys or passwords, are masked in the command text and output.

### The agent organisation as first customer
The organisation's bots already exist as agent accounts under Integrations, with `Agent · <team>` roles and their own credentials. Giving a role **Use sandboxes** is all they need: no new accounts, no edits to their files.

| Factory per-ticket setup | Sandbox |
|---|---|
| own git worktree and branch | own checkout on a branch per task |
| own app copy on its own ports | own container and network |
| own database copies | own new databases on the shared sandbox server |
| one recording at a time | one recording per host, others wait |
| memory guard | host refuses to start without enough free memory |

**Profiles, departments, expertise, org chart and the file importer are delivered by ticket W16** ("Hire agents like employees"), which defines the same source files, external id (`bot`), vocabulary and idempotent re-sync. This ticket builds no second copy. Where W16 is on `main`, the sandbox screens show the agent's title and department, the responsible person is W16's, and the branch uses the external id. Until then the responsible person is the person who created the agent's integration, and the branch uses a slug of the agent's name.

## Journey
1. Admin: `/sandboxes` → Hosts → Add host (Local Docker) → Templates → New template → Quotas. `/access/roles`: give the agent's role **Use sandboxes**.
2. Agent: signs in at `/oauth/token`, `POST /api/sandboxes` for its task, runs commands, records, collects files, releases.
3. Person: watches under Running, can Stop with a reason, then reads History, the sandbox page and `/access/audit`.
4. A second person without access sees no data.

Expected at the end: the work is saved to the task, the container and databases are gone, every command is in the audit log. Screens are in `.factory/cuj/cuj.md`.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1–A28).

## Build order
Small PRs, one concern each: (1) provider interface, local provider, templates, lifecycle, databases; (2) commands, files, recordings, audit; (3) quotas, idle stop, admin screens.

## Metric
Share of agent tickets whose build and recording ran in a sandbox; zero sandboxes or sandbox databases left 10 minutes after removal; refusals by quota per week.

## Out of scope
Building any provider other than local Docker; the vault itself (W14); interactive terminal or taking over a sandbox; MCP tools for sandboxes; changing the factory's own tools; agent profiles, org chart and import (W16); assigning work, stand-ups and agent documents (other tickets); building images from the UI; snapshots and resume.

## Risk
Owner approval needed: new permissions and access rules, stored host and database credentials, server settings, database migrations, deletion of sandbox databases, control of the local container engine.

## Rulings
- Ruling: the technology and provider names the owner listed (Docker, Kubernetes, AWS, Azure, GCP, PostgreSQL, ArangoDB) appear where a user must pick them; no competing product is named anywhere · a provider cannot be chosen without its name · rename the labels.
- Ruling: local Docker only is built; remote Docker and Kubernetes also show "Not configured" · the added scope says to build and test only the local provider · a remote endpoint waits for a follow-up.
- Ruling: the organisation data model and importer requested for this ticket are taken from W16 and not built twice · two importers and schemas for the same files would conflict · if W16 is rejected or lacks something, a follow-up ticket adds it here. W16 spec review notes the `ORG.md` "Owns" tables are not yet imported; that must be fixed there for a lossless load.

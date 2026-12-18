# Approvals inbox: rulings for the owner

## Ruling: the model snapshot change stays (owner to record it)

**What:** `backend/ValuePulse.Backend/Migrations/AppDbContextModelSnapshot.cs` is changed on this branch and is **not**
reverted. It belongs to the migration `20261213231026_AddApprovalsInbox`, added by hand on 2026-12-13 (commit
`eb710d66`). The snapshot only gains lines.

**Why:** reverting it would leave the migration and the model out of step: the next generated migration would try to
create the approval tables and the supervisor column again. The builder is also not allowed to change migration files.

**Why the diff gate stops it:** `tools/migration-check.py` does not count this migration as additive, because `Up()`
adds the nullable column `SupervisorUserId` to the existing `ServicePrincipals` table. It therefore needs the owner's
approval, not Atlas's.

**Owner action:** if you approve the migration, record it for the gate by adding this line to the factory's
`approvals/W11.migrations` (path and file version, separated by one space):

```
backend/ValuePulse.Backend/Migrations/AppDbContextModelSnapshot.cs cce6fbf211418754cdcc40100d7d028ce5c106fe
```

Until that line exists, every build round stops at the same gate. The line stops matching if the snapshot changes
again, for example when a later merge of main brings another migration. The two new migration files are not flagged
by this gate; they still need your approval at merge.

**Cost if wrong:** one nullable column and two new tables reach the database. `Down()` drops all three, which loses any
approval records and supervisor settings made since.

## Ruling: an AI agent's supervisor is set on Access management → Agents

**What:** the Agents screen and its API (`supervisorUserId`, 0 clears) set the supervisor, with the same rule as every
other change to an agent: role administration, and nothing the agent holds that you lack. Integrations keeps its own
setting for integrations that are not agents. The spec's definition and journey step 1 now say so.

**Why:** main manages AI agents there and Integrations refuses every change to an agent.

**Cost if wrong:** a supervisor sees the agent's requests, and decides those that name no approver if they hold
"Approve agent requests". Anyone who can edit the agent can choose that person, including themselves.

## Two permission rulings to check at merge

**Company admins get "Approve agent requests" at startup, not in the migration.** For a company where no role has any
approval permission, roles with `company.companyUpdate` get `approvals.decide`. Cost if wrong: if your admin roles are
defined differently, some people get, or miss, the permission. If an admin later removes every approval permission from
every role, the next restart grants it again.

**An approver may hand out "Ask for approval" without holding it.** Nobody holds it at first, and the usual rule ("you
can't hand out permissions you don't have") would stop every existing company's admin from setting up an agent. The
exception covers only `approvals.request`, and only for someone with `approvals.decide`. Cost if wrong: an approver can
let a role create approval requests; it gives no right to approve or to read anything else.

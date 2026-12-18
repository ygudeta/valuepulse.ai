# A vault for the credentials agents use

## User need
Admins and credential owners in a company where people and AI agents work side by side need to hand an agent an API key,
repository token or service password without putting it in a file, say what it is for and until when, take it back at
once, and see every read.

## Who can do what
| Action | Role administrator (`roles.roleUpdate`) | The secret's owner | Grantee with an active grant | Anyone else |
|---|---|---|---|---|
| Create a secret | yes | no | no | no |
| See name, description, owner, grants, access log | all secrets | own secrets | name, description, own grant only | nothing |
| Grant, revoke a grant, rotate, approve or decline requests | yes | own secrets | no | no |
| Revoke the whole secret, change the owner | yes | own secrets: revoke only | no | no |
| Fetch the value (API token only) | only with a grant | only with a grant | yes | no |
| See the value in the UI | never | never | never | never |

The owner must be an active person, not a service account. A role administrator who grants themselves access is audited
like anyone else. Support sessions can neither manage secrets nor fetch values.
When the owner changes, the former owner loses management at once and their own grants on that secret are revoked.
A grantee sees a secret in the list only while their grant has started and not ended, and their account is active.
Every change (create, edit, rotate, revoke, grant, revoke a grant, approve, decline, request) is saved in one
transaction with its access-log row: if the row can't be written, the change is not made and the call answers 503.

## Journey
1. An admin opens Access Management, **Secrets** (`/access/secrets`), and presses **New secret**: name, value (masked
   input), description, owner. The list shows the secret; the value is gone from the screen.
2. On the secret page (`/access/secrets/{id}`) the admin presses **Grant access**: a person or agent, purpose (required),
   start (default now), end (required; presets 1 hour, 1 day, 30 days, or a date and time; at most 1 year).
3. The agent signs in at `/oauth/token` and calls `POST /vault/fetch` with `{"name": "billing-api-key"}`. It receives
   `{name, version, value, grantEndsAt}` with `Cache-Control: no-store`.
4. The admin presses **Rotate** and types the new value. The version goes up. The agent's next fetch returns the new
   value. The grants list shows who has read the current version and who last read an older one.
5. The admin presses **Revoke** on a grant, or **Revoke secret**. The next fetch is refused.
6. An agent without access asks for it (`POST /vault/requests` with name, purpose, hours). The owner sees the request on
   the secret page and approves or declines it.
7. The **Access log** tab shows every read, refusal and change: who, when, from where, version, purpose, grant.

Expected at the end: the agent works with the current value only inside its grant, and the owner can answer who read it,
when, from where and why.

## Contract (stable)
| Call | Who | Result |
|---|---|---|
| `POST /vault/fetch` `{name}` | API token of a person or agent | 200 `{name, version, value, grantEndsAt}`; 403 `{reason, message}` |
| `POST /vault/requests` `{name, purpose, hours}` | API token or signed-in person | 202, same answer whether or not the name exists |
| MCP `list_secrets` | agent or person | names, descriptions, own grant window and purpose; no values |
| MCP `request_secret_access` | agent or person | same as `POST /vault/requests` |

- Refusal `reason`: `not_granted`, `not_started`, `expired`, `grant_revoked`, `secret_revoked`, `token_required`.
  A caller who never had a grant always gets `not_granted`, whether or not the name exists.
- `token_required`: a browser cookie session cannot fetch, so the UI and anything running in the page never receive a value.
- No MCP tool returns a value, so a value does not enter a model conversation through ValuePulse.
- Names are unique per company, `a-z 0-9 . _ -`, up to 80 characters, and cannot be changed. Values are up to 16 KB.
  Purpose and description are up to 200 characters. A revoked secret's name is not reused.

## Security requirements
- Values are encrypted with the existing data-protection keys, with a protector purpose bound to the secret id and
  version, so a ciphertext copied onto another row does not decrypt. Revoking a secret erases its ciphertext; rotating
  erases the previous version's.
- No value in any response except `POST /vault/fetch`, and none in logs, error messages, audit detail, search or exports.
- **No record, no read:** if the access log line cannot be written, fetch returns an error and no value. Secret events are
  never collapsed (the 5-minute collapsing used for other resources does not apply).
- Permissions are checked on every fetch (no caching), so revoke and expiry take effect on the next call.
- A deactivated person or agent cannot fetch.

## How this beats the market
1. **One page per secret for the whole team.** People and agents are listed together, each with purpose, start, end,
   version last read, last read time and one-click revoke.
2. **Purpose travels with every read.** Each read line carries the grant and its purpose, not only the request.
3. **Rotation you can watch.** After a rotation the owner sees who has picked up the new value and who has not.
4. **A refusal an agent can act on.** A plain reason, and a request the owner approves on the same page.
5. **Somebody always answers for it.** A named owner is required, and the list flags grants ending within 7 days, grants
   never used, and owners or grantees who are deactivated.

## Acceptance criteria
| ID | Check | Seen on |
|---|---|---|
| A1 | Create a secret; it is listed with owner; the value is in no page text or API response; a duplicate name and a service-account owner are rejected | Secrets list |
| A2 | Grant an agent with purpose and end; grant without purpose or end is rejected | Secret page |
| A3 | The agent fetches and gets value and version with no-store; the log shows who, when, address, channel, version, purpose | Access log |
| A4 | Rotate; the next fetch returns the new value and version; grants show current or older version | Secret page |
| A5 | Revoke a grant; the next fetch is 403 `grant_revoked`; same for Revoke secret with `secret_revoked` | Secret page, log |
| A6 | A future grant gives `not_started`, a passed one `expired` | Access log |
| A7 | User 13 sees no other people's secrets, cannot create, grant, rotate or read logs (403), and fetch is `not_granted` | User 13's Secrets page |
| A8 | A person with a grant sees name and purpose but no value; a cookie-session fetch is `token_required` | Person's Secrets page |
| A9 | A refused agent files a request; the owner approves it; the agent's fetch then works | Secret page |
| A10 | A non-admin owner can grant, revoke and rotate their own secret and no other | Owner's secret page |
| A11 | The list flags a grant ending within 7 days, a never-used grant and a deactivated grantee | Secrets list |
| A12 | MCP `list_secrets` and `request_secret_access` work and return no value | Secret page (request) |
| A13 | Tests: stored column is not the plain value; swapped ciphertext fails; no value in captured logs or audit rows; audit write failure returns no value | Test run |

## Metric
Share of active grants that were read at least once in their window (high means grants match real need), and reads per
week through the vault by agent accounts.

## Out of scope
- Changing the password or key at the other service; rotation stores the new value that a person or agent supplies.
- Pushing a new value to a running process; "automatic" means the next fetch returns it. Agents should fetch at use time
  and not keep copies.
- Stopping an agent that has already read a value from keeping it. After revoking, rotate at the source.
- Grants to teams or roles, multi-step approval, start-on-approval scheduling, per-read notifications, rate limits.
- Moving existing files or existing connector and integration secrets into the vault.
- Copying secrets between environments.

## Risk
Owner approval needed: access policy (who may fetch), secret storage, a new database migration, audit logging.

Known limits for security review:
- The data-protection key ring is stored in the same database as the vault, and the code shows no key wrapping. Encryption
  at rest protects against reading the vault table alone, **not** against a copy of the whole database. Wrapping the key
  ring with an external key is a separate ticket for the owner to decide. UI copy must not claim more than this.
- The address in the access log follows the existing audit rule, which trusts `X-Forwarded-For`; a caller can forge it
  unless the proxy in front overwrites that header.

## Rulings
- Managing secrets uses `roles.roleUpdate`, as Integrations does, not a new permission scope · no role migration ·
  cost if wrong: a later ticket adds a dedicated scope.
- The vault reuses the existing data-protection keys as the ticket asks · cost if wrong: re-encrypt after key wrapping.
- Requests for vault access live on the secret page, not in the data access request queue · keeps the change small ·
  cost if wrong: move them later.

# Approvals inbox

## User need
AI agents need a person's yes before some actions: accept a spec, merge, read data, write or send something, or spend over a budget. The people accountable need one place to see what is asked, check the evidence and decide, and the agent needs a clear answer it can act on.

## Words used here
- **Request**: what, why, exact action, evidence, kind, risk, approvers, expiry.
- **Kind**: Spec, Merge, Data access, Write or send, Spend, Other.
- **Risk**: Low, Medium, High. Stated by the agent. Spend and Write or send are never lower than Medium.
- **Own**: the owner recorded on the agent's integration (for an AI agent: its responsible person). **Supervise**: the supervisor set on that integration (new field). For AI agents both are set at Access management → Agents; for other integrations at Access management → Integrations.

## Permissions (checked on the server)
| Permission | Who has it at first | Allows |
|---|---|---|
| Ask for approval (`approvals.request`) | no role; an admin adds it to agent roles | create, read, reply to, use and withdraw its own requests |
| Approve agent requests (`approvals.decide`) | Owner and Admin | decide, ask and delegate on requests where the person is an approver |

- Eligible approver = an active person with `approvals.decide` who is named on the request (directly or by role). If none are named, the agent's owner and supervisor who hold the permission.
- Never eligible: the requester, any agent or integration account (even with the permission), a person from another company.
- A request with no eligible approver is refused at creation with a message saying why.
- Seeing: eligible approvers, the delegate, the requester, the agent's owner and supervisor (view only when not eligible). Everyone else gets "not found".
- Data access and ontology action requests keep their existing rules. The inbox lists them and calls the same decision code.

## Journey
1. An admin gives the agent's role "Ask for approval" (Access management → Roles) and sets the agent's responsible person and supervisor (Access management → Agents).
2. The agent gets a token at `/oauth/token` and creates a request.
3. Each eligible approver sees a count on **Approvals** in the top bar, gets a CollabIQ message and an email. Both carry a link only, never approve or reject buttons.
4. The approver opens `/approvals`, filters by agent, kind, risk or age, and opens the request.
5. They open the evidence, may ask a question (the request stays pending; the agent replies), or delegate to another eligible person with a note.
6. They approve or reject with a comment (required to reject, and to approve High risk).
7. The waiting agent receives the decision, then marks the approval used when it does the action.
8. The request page keeps the full history. Expired requests show "Expired: not approved".

## Agent API (stable contract)
All under `/api/approvals`, bearer token, company taken from the token.

| Call | Purpose | Notable answers |
|---|---|---|
| `POST /` `{title, why, kind, risk, action, evidence[], approverUserIds[], approverRoleIds[], expiresAt, requestKey?}` | create; same `requestKey` returns the same request | 201; 400 with reason; 403 |
| `GET /{id}?wait=0..30` | read; with `wait`, returns as soon as the status or thread changes, else after the wait | 200; 404 |
| `POST /{id}/messages` `{text}` | reply to or ask on the thread | 409 when closed |
| `POST /{id}/use` `{action}` | consume an approval once, sending the action about to be performed | 200; 409 `not_approved`, `expired`, `action_changed`, `already_used` |
| `POST /{id}/withdraw` | requester cancels while pending | 409 |

- `status`: pending, approved, rejected, expired, withdrawn. `used` is a separate flag.
- `expiresAt`: from 1 minute to 30 days ahead. Required.
- `action`: text up to 4,000 characters. It cannot be edited after creation; a changed action needs a new request.
- Evidence items are `{label, type: file|product|page|link, ref}`. `link` must be https; the others point at ValuePulse items in the same company.
- Limits: title 200, why and comment 2,000, 20 evidence items, 50 pending requests per agent.

## Inbox rules
- Tabs: **To decide**, **My agents** (all requests from agents I own or supervise), **Decided**.
- Filters: agent, kind, risk, age (under 1 hour, under 1 day, older). Filters combine.
- Sort: soonest expiry first, then oldest.
- Evidence opens with the approver's own access. A file or product they cannot open shows "You can't open this" and no name or content from it beyond the agent's label.
- High risk: Approve stays disabled until each evidence item the approver can open has been opened and a comment is written. Items they cannot open are listed in a warning they must tick. The server enforces the same.
- Text from agents is shown as plain text.
- Keyboard and screen reader: every control is a real button or field with a label; status is text, not colour alone. Usable at 390 px width.

## Audit
Created, notified (each channel, sent or failed with a reason), opened, evidence opened, question, reply, delegated, approved, rejected, expired, withdrawn, decision delivered, used, refused attempts. Shown on the request page and written to the existing audit log. No secrets or full evidence content in either.

## How this beats the market
1. **One queue with accountability:** agent requests, data access and ontology actions together, plus everything asked by the agents you own or supervise.
2. **A yes is tied to the exact action:** it works once, and a changed action or a passed deadline voids it.
3. **Separation of duties by default:** requesters and agent accounts can never approve, and delegation only goes to people who could approve anyway.
4. **Evidence with your own access:** you see what you cannot open, and high-risk requests need the evidence opened and a comment in the app.
5. **Ask without deciding:** questions, replies and the decision sit in one readable timeline.

## Acceptance criteria
`.factory/acceptance.json` is the checkable list (A1 to A14).

## Metric
Median time from request to decision, and the share of requests decided before expiry (target over 90%). Both come from the audit events.

## Out of scope
MCP tools for approvals; decide buttons inside email or chat; standing out-of-office delegation; several approvals required per request; editing the action before approving; outgoing webhooks; WorkIQ file-share requests; changing who may decide data access or ontology actions; blocking actions of agents that do not ask.

## Risk (owner approval needed before merge)
Access policy (two new permissions, new decision endpoints), database migration (request and event tables, supervisor field), and a background job that expires requests.

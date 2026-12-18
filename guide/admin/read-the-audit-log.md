---
title: "Read the audit log"
description: "Find who did what in your company, through which channel, and whether it was allowed, and download it as CSV."
---

The audit log records every access and change in the company: who did it (a person, an integration or the system), through which channel, what, on which resource, and whether it was allowed.

## Before you start

- Only people who administer roles or the company can read the audit log (permission to update roles or company settings).
- The page shows how long events are kept, for example *Kept for 365 days*.

## Steps

1. Open the gear icon, choose **Access Management**, then **Audit log**.
2. Narrow the list with the filters:
   - **From** and **To** dates.
   - **Anyone**: pick a person or an integration (integrations show "(Integration)" after their name).
   - **Any channel**: for example `ui`, `api`, `chat`, `mcp`, `job`, `promotion` or `cli`.
   - **Any kind**: the type of resource.
   - **Any outcome**: **Allowed** or **Denied**.
   - **Search actions, resources, details, IP**.
3. Read the table: **Time**, **Who**, **Channel**, **Action**, **Resource**, **Outcome** and **Rows** (for queries, how many rows were returned). Denied events are marked **Denied** in **Outcome**.
4. Select a row to see more: the **Detail**, the person's email, the IP address and the **Request** id.
5. Select **Load more** at the bottom to see older events.

![Audit log with a row expanded](../images/admin/read-the-audit-log-1.webp)

## Download the log

Select **Download CSV** to save the events that match your filters.

## Examples

- To see what an integration did last night: set **From**, pick the integration under **Anyone**, and check the **Action** column.
- To find blocked attempts on a data product: set **Any outcome** to **Denied** and search for the product name.
- To review a provider support visit: look for rows where **Who** shows **Provider support**.
- To check a promotion between environments: set **Any channel** to `promotion`. Exports and applies are recorded as `promotion.export` and `promotion.apply`.

- To see what an AI agent did on a command line: set **Any channel** to `cli`. Each command, file change and blocked attempt is one row, with the command or file path in **Detail**. Blocked attempts show as **Denied**.

## Command-line activity of AI agents

Agents that work outside ValuePulse, for example in a coding tool, can report what they did to `POST /audit/agent-activity`. An agent can report only for itself, signed in with its own account. The events are what the agent's runner reported, not something ValuePulse observed. Passwords, tokens and keys are removed, and file contents and command output are never stored.

## Related

- [Review access risk](review-access-risk.md)
- [Allow or revoke support access](support-access.md)
- [Create an integration](create-an-integration.md)

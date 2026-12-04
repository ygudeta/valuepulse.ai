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
   - **Any channel**: for example `ui`, `api`, `chat`, `mcp`, `job` or `promotion`.
   - **Any kind**: the type of resource.
   - **Any outcome**: **Allowed** or **Denied**.
   - **Search actions, resources, details, IP**.
3. Read the table: **Time**, **Who**, **Channel**, **Action**, **Resource**, **Outcome** and **Rows** (for queries, how many rows were returned). Denied events are marked **Denied** in **Outcome**.
4. Select a row to see more: the **Detail**, the person's email, the IP address and the **Request** id.
5. Select **Load more** at the bottom to see older events.

[//]: # "screenshot: /access/audit — Audit log filters and a row expanded with Detail"

## Download the log

Select **Download CSV** to save the events that match your filters.

## Examples

- To see what an integration did last night: set **From**, pick the integration under **Anyone**, and check the **Action** column.
- To find blocked attempts on a data product: set **Any outcome** to **Denied** and search for the product name.
- To review a provider support visit: look for rows where **Who** shows **Provider support**.
- To check a promotion between environments: set **Any channel** to `promotion`. Exports and applies are recorded as `promotion.export` and `promotion.apply`.

## Related

- [Review access risk](review-access-risk.md)
- [Allow or revoke support access](support-access.md)
- [Create an integration](create-an-integration.md)

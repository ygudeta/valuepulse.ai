---
title: "Administration"
description: "Manage people, permissions, sign-in security, AI models and company settings in valuepulse."
---

This section is for the people who run valuepulse for their company: adding people, deciding what they can do, approving data access, keeping sign-in secure, and choosing which AI models the platform uses. Most of it lives on one page, **Access Management**.

## Where to find it

Open the gear icon in the top bar to see the **Settings** menu. The admin items are:

| Menu item | What it opens | Who sees it |
|---|---|---|
| **Access Management** | Users, teams, roles, domains, access requests, data access, access risk, sign-in security, integrations, support access and the audit log (`/access`) | People who can list users or roles, or open governance |
| **Company** | Company details, payment details and industry (`/company`) | People who can read company details |
| **AI Models** | Which model each AI feature runs on (`/aimodels`) | People who can list AI models |
| **Jobs** | Scheduled and running jobs (`/jobs`) | People who can list jobs |
| **Operations › Workflows** | Approval requests (`/workflows`) | People who can list workflows |

You see only the items your role allows. If something below is missing for you, ask an administrator to give your role the permission.

[//]: # "screenshot: /access/users — Access Management page with the left navigation and the Users table"

## How access works in valuepulse

- **Roles** are named sets of permissions. Every person has one primary role and can hold more. Permissions from all of them add up.
- **Teams** group people who need the same permissions. A child team inherits everything from its parent. Everyone at the company is in the root team, so give the root team only what everyone should have.
- **Added permissions** can be given to one person directly, optionally until a date and with a reason.
- **Domains** (Finance, Flight Operations…) tag data products and people. You can let a role or team find, or also read, the data products of a domain.
- **Data access** to a data product is read-only, time-limited and usually comes from an approved **access request**.

See [key concepts](../get-started/key-concepts.md) for the terms used across valuepulse.

## Tasks

People and permissions
- [Add a user](add-a-user.md)
- [Create a team](create-a-team.md)
- [Create a role and set its permissions](create-a-role.md)
- [Manage domains](manage-domains.md)

Data access
- [Handle access requests](handle-access-requests.md)
- [Grant data access to a product](grant-data-access.md)
- [Review access risk](review-access-risk.md)

Sign-in and security
- [Connect Microsoft Entra ID](connect-microsoft-entra.md)
- [Require two-step verification](require-two-step-verification.md)
- [Set up your own two-step verification](set-up-two-step-verification.md)
- [Create an integration](create-an-integration.md)
- [Allow or revoke support access](support-access.md)
- [Read the audit log](read-the-audit-log.md)

Platform settings
- [Configure AI models](configure-ai-models.md)
- [Update company settings](company-settings.md)
- [Track jobs and approve workflows](jobs-and-workflows.md)
- [Promote content between environments](promote-between-environments.md)

## Related

- [Data products](../data-products/index.md)
- [Troubleshooting](../troubleshooting.md)

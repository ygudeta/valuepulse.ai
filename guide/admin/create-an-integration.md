---
title: "Create an integration"
description: "Give a script, CI job, MCP client or connected app its own client id and secret, limited to one role."
---

An integration lets something other than a person call ValuePulse: a script, a CI job, an MCP client or a connected app. Each integration signs in with a client id and secret, gets only its role's permissions (not what everyone gets), and appears in the audit log.

## Before you start

- You need permission to update roles to create or change integrations.
- Create or pick a role that holds only what the integration needs. See [Create a role and set its permissions](create-a-role.md).
- Have a secret manager or CI secret store ready. The secret is shown once.

## Steps

1. Open the gear icon, choose **Access Management**, then **Integrations**.
2. Select **New integration**.
3. Enter a **Name** (for example *Nightly KPI export*) and, optionally, **What it's for**.
4. Under **Role (what it may do)**, pick the role. The number in brackets is how many permissions it has.
5. Select **Create**.
6. The **Copy this secret now** panel shows the **Client id** and **Secret**, plus an example command to get a token. Copy the secret with the copy button and store it.
7. Select **I've stored it**.

[//]: # "screenshot: /access/integrations — Copy this secret now panel with Client id, Secret and token command"

The example command requests a token with the client credentials grant:

```bash
curl -s -X POST https://<your-valuepulse-api>/oauth/token \
  -d grant_type=client_credentials \
  -d client_id=<client id> \
  -d client_secret=<secret>
```

Use the returned access token as a bearer token when the integration calls the ValuePulse API.

## Manage an integration

Each integration in the list shows its **Client id**, **Role (what it may do)** and **Last used**. Under **Secrets** you see each secret's **Expires** and **Last used** dates.

- **New secret** creates another secret, so you can rotate without downtime. Store it, update your job, then revoke the old one.
- **Revoke** on a secret stops tokens issued with it immediately.
- **Disable** pauses the integration; **Enable** turns it back on. Disabled integrations are marked **Disabled**.
- **Delete** removes the integration. Its secrets stop working and its tokens end immediately.

## What happens next

Everything the integration does is recorded in the [audit log](read-the-audit-log.md) under the integration's name, marked **Integration**. Integrations are also how you run [promotion between environments](promote-between-environments.md).

## Related

- [Read the audit log](read-the-audit-log.md)
- [Promote content between environments](promote-between-environments.md)

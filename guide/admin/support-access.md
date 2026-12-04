---
title: "Allow or revoke support access"
description: "Let the valuepulse provider team into your organization for a limited time, see their visits, and end access."
---

Support access lets the valuepulse provider team into your organization as an administrator for a limited time, for example to help with setup or a problem. Each visit lasts at most an hour, needs a reason, and everything done is in your audit log under "valuepulse support".

## Before you start

- You need the **Company Update** permission (under **Company** in a role's permissions) to see, grant or revoke support access. Without it, the **Support access** section still appears in the menu, but it shows only an error code (403) instead of the controls.
- Until you grant it, the provider can't enter your organization.

## Grant support access

1. Open the gear icon, choose **Access Management**, then **Support access**.
2. Pick how long the provider may come in: **1 hour**, **24 hours**, **3 days** or **7 days**.
3. Optionally add a **Note for the provider (optional)**, for example *Help Maya Chen with the Snowflake connection, ticket 1042*.
4. Select **Grant access**.

The status line now reads *Access is granted until* a date and time, with who granted it and your note.

[//]: # "screenshot: /access/support — Support access with duration buttons, note and the granted status"

## Revoke support access

Select **Revoke now** on the status line. The provider can no longer enter, and the grant shows as **revoked** in the list.

## See what the provider did

- **Visits** lists each time the provider **Entered** and **Left**, with the reason they gave.
- **Grants** lists every grant as **active**, **expired** or **revoked**, with its period, who granted or revoked it, and the note.
- For each action taken during a visit, open the [audit log](read-the-audit-log.md); those rows are marked **Provider support**.

> **Note:** During a visit, a banner reads *Support mode: you are in* your organization *as valuepulse support until* a time, with **Return to my organisation**. Support access can only be granted by the organization's own administrators, so the provider can't extend its own access.

## Related

- [Read the audit log](read-the-audit-log.md)
- [Require two-step verification](require-two-step-verification.md)

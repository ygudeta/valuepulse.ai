---
title: "Require two-step verification"
description: "Choose who must sign in with an authenticator code, set a grace period, and reset someone who lost their phone."
---

Two-step verification asks people for a 6-digit code from an authenticator app after they sign in. You decide who must use it on the **Sign-in security** page.

## Before you start

- You need permission to update roles to change the policy, and permission to update users to reset someone's verification.
- The policy applies to browser sign-ins. Integrations and other API clients use their own credentials. See [Create an integration](create-an-integration.md).

## Set the policy

1. Open the gear icon, choose **Access Management**, then **Sign-in security**.
2. Under **Who must use two-step verification**, choose one:

   | Option | Effect |
   |---|---|
   | **Everyone** | Everyone signs in with a second step: their authenticator app, or Microsoft when it already asked for one. |
   | **Admins only** | People who can manage users, roles or access must use it; others can turn it on. |
   | **Off** | Nobody is required to. People who set it up are still asked for it. |

3. Set **Grace period (days)** (0–90). People who haven't set it up yet can keep working for this many days, with a reminder.
4. Select **Save**.

![Who must use two-step verification and Grace period](../images/admin/require-two-step-verification-1.webp)

## Check who has set it up

The **Users** table on the same page shows *Users · N/M on* and, for each person, **Two-step verification** (**On**, **Setting up** or **Not set up**), **Last used** and how many recovery codes they have left. Filter it by **Name**.

## Reset someone's verification

If Liam Patel loses his phone:

1. Find him in the **Users** table on **Sign-in security**.
2. Select **Reset** and confirm.

He sets up a new authenticator at his next sign-in.

## What happens next

- During the grace period, people who haven't set it up see a reminder: *Set up two-step verification by* a date.
- After the grace period, they must set it up before they can continue. See [Set up your own two-step verification](set-up-two-step-verification.md).

## Related

- [Connect Microsoft Entra ID](connect-microsoft-entra.md) — organization sign-in and the Entra directory, on the same page
- [Set up your own two-step verification](set-up-two-step-verification.md)
- [Read the audit log](read-the-audit-log.md)

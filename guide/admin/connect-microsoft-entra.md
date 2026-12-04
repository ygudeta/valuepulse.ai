---
title: "Connect Microsoft Entra ID"
description: "Let people from your organization sign in, find Entra people and groups in pickers, and keep teams in step with Entra groups automatically."
---

valuepulse can use your organization's Microsoft Entra ID in two ways:

- **Organization sign-in** — trust your Microsoft Entra tenant (or Google Workspace domain) so people from it can sign
  in, and optionally join on their own.
- **Microsoft Entra directory** — automatic identity management. valuepulse reads people and groups from Entra with
  read-only permissions: you find them in every people picker, teams follow linked Entra groups, and accounts that are
  disabled in Entra are turned off in valuepulse. No SCIM app is needed.

Both are on the **Sign-in security** page.

## Before you start

- You need permission to update roles to change organization sign-in and to connect, sync or disconnect the
  directory.
- The server must have a Microsoft sign-in app configured (the `Authentication:Bff:Microsoft` client id and secret).
  If it isn't, the page says "Microsoft sign-in isn't configured on this server, so the directory can't be
  connected." See [Secrets & config](../devops/secrets.md).
- In that app's **App registration** in the Microsoft Entra admin center, your Entra administrator:
  1. Adds the **application** permissions (not delegated) **User.Read.All** and **GroupMember.Read.All** for
     Microsoft Graph.
  2. Adds a **Web** redirect URI that ends in `/access/directory/consent` on your valuepulse API address, for example
     `https://valuepulse.example.com/api/access/directory/consent`. Environments built with the deploy kit serve the
     API under `/api`.
- Connecting needs an Entra administrator who can grant admin consent (**Global Administrator** or **Privileged Role
  Administrator**).

## Set up organization sign-in

1. Open the gear icon, choose **Access Management**, then **Sign-in security**.
2. Under **Organization sign-in**, find **Microsoft Entra tenants** and **Google Workspace domains**.
3. Sign in with your work account, then select **Add my Microsoft organization** (or **Add my Workspace domain** if
   you signed in with Google). You can only add the organization you are signed in with.
4. To let new people from these organizations in without adding them by hand, turn on **Let new people from these
   organizations join automatically**. They join as **New member**, with no permissions until you grant them some.

To remove a tenant or domain, select the cross next to it (**Remove**).

A Microsoft sign-in can only claim an account you created by email when it comes from a listed tenant. See
[Add a user](add-a-user.md).

[//]: # "screenshot: /access/security — Organization sign-in with a Microsoft Entra tenant listed and auto-join on"

## Connect the directory

1. On **Sign-in security**, find **Microsoft Entra directory**. Its status reads **Not connected**.
2. Select **Connect Microsoft Entra directory**. Microsoft's admin consent page opens.
3. The Entra administrator reviews the read-only permissions and accepts. While you wait, the status reads **Waiting
   for consent**.
4. You return to **Sign-in security** and see "Microsoft Entra directory connected." The status reads **Connected**.

The card then shows the **Tenant**, **Teams with linked groups**, **Managed members** and **Last sync** with what it
changed, for example *3 added · 1 removed · 0 deactivated*. If something goes wrong, the status reads **Needs
attention** with the reason.

[//]: # "screenshot: /access/security — Microsoft Entra directory card, Connected, with Last sync and Sync now"

## Find Entra people and groups in pickers

Once the directory is connected, people pickers search Entra as you type (at least 2 characters), next to the people
who already have an account:

- **Add members** to a team or role in **Access Management**.
- **Grant access** to a data product. See [Grant access to a data product](../data-products/grant-access-to-a-data-product.md).

Entra results carry a **From Entra** chip (**Guest** for guest accounts). When you pick someone who has no valuepulse
account yet, valuepulse creates it on the spot: active, as **New member**, linked to their Entra account, so their
first Microsoft sign-in lands in it.

## Link an Entra group to a team

A linked group's members, nested groups included, become the team's **managed members**: the directory adds and
removes them for you. People you add by hand stay as they are.

1. Open the gear icon, choose **Access Management**, then **Teams**, and open the team, for example *Flight Ops analysts*.
2. Select **Link Entra group**.
3. Type in **Search Entra groups…** and pick the group. A group already linked elsewhere shows **Already linked to**
   that team.
4. Read the preview: **Would add** and **Would remove** counts with names, and how many people are in the group
   (nested groups included) and how many have no valuepulse account yet. Those people join the team when they first
   sign in with Microsoft.
5. Select **Link and apply**.

The team's page now shows **Linked Entra groups** with each group's size, nested groups and who linked it. In the
**Teams** list, the **Linked to** column shows the groups. Managed members show **From Entra**; hover it to see which
group they come from. You can't remove a managed member by hand: remove them from the group in Entra, or unlink the
group.

To unlink, select **Unlink** next to the group. valuepulse tells you how many people are in the team only through this
group and will leave it, or "Nobody leaves the team."

[//]: # "screenshot: /access/teams — Link Entra group dialog with the Would add / Would remove preview"

## How the directory stays in sync

- **At each Microsoft sign-in** from the connected tenant, valuepulse refreshes the person's managed team memberships
  from their Entra groups (nested included). If Entra can't be reached, the sign-in still works.
- **Every 15 minutes**, a background sync follows changes in Entra: groups whose members changed, directly or in a
  nested group, and accounts that were disabled, deleted or enabled again.
- **Sync now** on the directory card re-reads every linked group immediately.

**Disabled accounts:** when an account is disabled or deleted in Entra, valuepulse deactivates it and refuses its
Microsoft sign-in. When the account is enabled again, valuepulse brings it back.

**Safety hold-back:** valuepulse never applies a removal that would leave nobody able to administer access. Held-back
removals show on the card as, for example, *2 removals held back (they would lock everyone out of administration)*.

**Audit:** every change the directory makes is in the audit log, with the directory as the actor, for example
`directory.connect`, `directory.sync`, `team.entra.link`, `team.entra.unlink`, `team.member.add`,
`team.member.remove`, `user.create`, `user.deactivate` and `user.reactivate`. See
[Read the audit log](read-the-audit-log.md).

## Disconnect the directory

1. On the directory card, select **Disconnect**.
2. Confirm "Disconnect the directory? People who are in teams only through linked Entra groups leave those teams. The
   links are kept for when you reconnect."

Accounts stay. Pickers stop searching Entra, and the links come back into effect if you connect again.

## What happens next

- Grant the linked teams the permissions they need. See [Create a team](create-a-team.md) and
  [Create a role](create-a-role.md).
- Decide who must use two-step verification. See [Require two-step verification](require-two-step-verification.md).

## Related

- [Add a user](add-a-user.md)
- [Create a team](create-a-team.md)
- [Read the audit log](read-the-audit-log.md)

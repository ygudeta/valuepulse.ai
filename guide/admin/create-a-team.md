---
title: "Create a team"
description: "Group people who need the same permissions and let child teams inherit them."
---

A team gives the same permissions to everyone in it. Teams are usually easier to manage than handing out roles one by one. A child team inherits everything its parent has.

## Before you start

- You need permission to create roles to create teams (teams and roles are managed by the same people). A team's maintainers can add and remove its members.
- Every company has a root team that contains everyone, shown as *Everyone at Acme Air* for Acme Air.
  Give the root team only what every person should have.

## Steps

1. Open the gear icon, choose **Access Management**, then **Teams**.
2. Select **Create team**.
3. Enter a **Name**, for example *Finance analysts*, and an optional **Description**.
4. Pick a **Parent team**. The new team inherits the parent's permissions.
5. Select **Create**. The team's page opens.

[//]: # "screenshot: /access/teams — Create team dialog with Name, Description and Parent team"

## Add members

1. On the team page, open the **Members** tab and select **Add members**.
2. Search for people with **Search people…** and select them.
3. Choose **Member** (gets the team's permissions) or **Maintainer** (also adds and removes members).
4. Select **Add** to confirm.

To change someone's membership type, use the selector in their row. To take them out, select **Remove**.

> **Note:** You can't change your own membership in a team.

## Give the team permissions

1. Open the **Permissions** tab. Inherited permissions from parent teams show here too; turn on **Show inherited** to see them.
2. Select **Add permissions**, tick what the team needs, then select **Next** and **Add** to confirm.

## Other tabs

- **Child teams** lists teams under this one. Child teams inherit this team's permissions.
- **Settings** lets you rename the team, change its description or move it under another **Parent team**. Moving a team changes what it and its child teams inherit. Select **Save** when done.
- **Delete team** is at the bottom of **Settings**. Its members lose the team's permissions. A team with child teams can't be deleted. To confirm, type the team's name and select **Delete**.

## What happens next

Members get the team's permissions right away. On each person's page, the **Permissions** tab shows the team as the source, including the team they are actually in when the permission is inherited.

## Related

- [Add a user](add-a-user.md)
- [Create a role and set its permissions](create-a-role.md)
- [Manage domains](manage-domains.md)

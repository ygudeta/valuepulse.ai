---
title: "Create a role and set its permissions"
description: "Define a named set of permissions and give it to people."
---

A role is a named set of permissions, such as *Finance analyst*. People hold one primary role and can hold more; permissions from all of them add up. For groups of people, a [team](create-a-team.md) is often easier to manage.

## Before you start

- You need permission to create roles. Without it, the **Create role** button doesn't show.
- You can only add permissions you hold yourself.

## Create the role

1. Open the gear icon, choose **Access Management**, then **Roles**.
2. Select **Create role**.
3. Enter a **Name**, for example *Finance analyst*, and an optional **Description**.
4. Select **Create**. The role's page opens on its **Permissions** tab.

In the Roles list, each role shows a **Technical** or **Business** badge, its number of **Members** and **Permissions**, and its **Description**.

![Roles list with Technical, Business and Built-in badges](../images/admin/create-a-role-1.webp)

## Set its permissions

1. On the role's **Permissions** tab, select **Add permissions**.
2. On **Select permissions**, tick the permissions the role needs. Each permission says what it lets people do. Use **Filter areas and permissions…** or **Select all** for a whole area.
3. Select **Next**, check the list on **Review**, then select **Add** to confirm.

To take a permission away, use the remove button in its row.

![Add permissions wizard on Select permissions](../images/admin/create-a-role-2.webp)

## Add people to the role

1. Open the **Members** tab and select **Add members**.
2. Search for people and select them, then select **Add** to confirm.

Members show as **Primary** or **Additional**. Removing a role from someone who holds it as an additional role leaves their primary role as it is. Someone's only role can't be removed; give them another primary role first from their user page.

## Rename or delete the role

On the **Settings** tab you can change the **Name** and **Description**, then select **Save**.

**Delete role** works only when nobody holds the role. If it has members, remove them first. To confirm, type the role's name and select **Delete**.

> **Note:** valuepulse keeps at least one active person able to manage roles and users, so you can't remove the last permissions that would lock everyone out.

## Related

- [Add a user](add-a-user.md)
- [Create a team](create-a-team.md)
- [Create an integration](create-an-integration.md) — integrations act with a role's permissions

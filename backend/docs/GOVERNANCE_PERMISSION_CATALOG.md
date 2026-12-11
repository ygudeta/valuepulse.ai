# Governance permission catalog

How ValuePulse exposes **role permissions**, **JWT `scope` claims**, **per-resource grants**, and **effective permission chips** in list/detail API payloads.

## Sources of truth

| Artifact | Location | Purpose |
|----------|----------|---------|
| **Governance catalog** | [`GovernancePermissionDictionary.cs`](../ValuePulse.Backend.Models/API/Governance/GovernancePermissionDictionary.cs) | `BuildScopes()`: ordered scopes and permission keys/labels (`list` flag where applicable). Lookup helpers: `AsScopePermissionLookup`, `GetPermissionLabelOrKey`, `GetListFlag`. |
| **Legacy matrix** | [`LegacyScopePermissionCatalog.cs`](../ValuePulse.Backend.Models/API/LegacyPermissions/LegacyScopePermissionCatalog.cs) | Historical labels/keys only—**not** returned by `GET /enums/permissions` or `GET /roles`. Use when planning data migrations from very old role rows. |
| **HTTP catalog** | [`EnumsController`](../ValuePulse.Backend/Controllers/EnumsController.cs) `GET /enums/permissions` | Returns **`GovernancePermissionDictionary.CreateScopes()`** — a JSON **array** of `{ key, label, permissions: [{ key, label, list? }] }`. |
| **Roles API** | [`RolesController`](../ValuePulse.Backend/Controllers/RolesController.cs) | Persists `RoleDB.Scopes` as `Dictionary<string, List<string>>` (jsonb). `MapRoleDbToFull` builds `RoleFull` using the governance dictionary for labels and the optional `list` bit on each `RolePermission`. |

There is **no** `version` / `categories` wrapper on `GET /enums/permissions` today—only the scope array. Bump clients when you change keys; coordinate with the optional SQL playbook in [`docs/migrations/governance_catalog_key_rewrite.sql`](./migrations/governance_catalog_key_rewrite.sql).

## `GET /enums/permissions` (shape)

Each element:

| Field | Meaning |
|--------|---------|
| `key` | Scope key stored in role JSON and used in JWT claims as `{scope}:{permission}`. |
| `label` | Section title in the role editor. |
| `permissions` | Ordered permission entries with `key`, `label`, and optional **`list`: true** when the capability is list-oriented (chips may surface that flag). |

Scopes currently emitted (order matters for UX): **`products`**, **`workflows`**, **`bi`**, **`explorer`**, **`repositories`**, **`jobs`**, **`connections`**, **`users`**, **`roles`**, **`threads`**, **`company`**, **`aimodels`**, **`efficiency`**, **`governance`**.

## Database: `RoleDB.Scopes`

Column **`Roles.Scopes`** — **jsonb** object: **scope key → string[]** of permission keys (same keys as in the governance catalog). Example:

```json
{
  "products": ["productsList", "productDetailsRead", "productUpdate"],
  "connections": ["connectionsList", "connectionUpdate"],
  "users": ["usersList", "userUpdate"]
}
```

## JWT claims

- Claim type: **`scope`**
- Value: **`{scopeKey}:{permissionKey}`** (example: `products:productDetailsRead`)

Issued from role rows in [`ApplicationSessionPrincipalFactory`](../ValuePulse.Backend/Services/Auth/ApplicationSessionPrincipalFactory.cs) and [`AccessTokenIssuer`](../ValuePulse.Backend/Services/Auth/AccessTokenIssuer.cs).

## Per-resource grants (Postgres)

Tables: **`ResourceGrants`**, **`ResourceGrantPermissions`**, **`ResourceGrantPrincipals`** (see EF migration `AddResourceGrants`).

Nested routes such as **`GET|POST /products/{id}/permissions`**, **`/explorer/...`**, **`/workflows/...`**, **`/connections/...`**, **`/jobs/...`**, **`/repository/...`**, **`/bi/{id}/permissions`**, **`/users/...`**, **`/roles/...`** use **`IResourceGrantService`**. Authorization for listing vs creating/updating/deleting grant rows follows the catalog keys **`…PermissionsList`**, **`…PermissionCreate`**, **`…PermissionUpdate`**, **`…PermissionDelete`** per scope (see **`ResourceGrantManageAuthorization`**); row owners still bypass JWT where the service applies an owner check (products, explorer, workflows, connections, user/role delegation).

Allowed permission keys **inside** each grant payload remain validated by **`ResourceGrantGovernanceRules`** (scope **connections**, **repositories**, **bi**, **users**, **roles** for grant governance—**not** legacy names like `resources` / `analytics` / `settings`).

User and role **delegation** grant kinds map to governance scopes **`users`** and **`roles`** respectively.

## List vs detail payloads

| Concern | List / light rows | Detail / full documents |
|---------|-------------------|---------------------------|
| **`permissions`** | Effective **chips**: `[{ key, label, list? }]` (`GovernancePermissionItemDto`), from **`IEffectivePermissionsService`**. | Same chip array: what the caller can do on that resource **right now** (JWT + grants). |
| **Grant rows** | Omitted from lights (no `ResourceGrantDto[]` on list DTOs). | Property **`grants`**: full **`ResourceGrantDto[]`** (same shape as `GET …/{id}/permissions`), via **`IResourceGrantEmbedService`** where applicable. |
| **Embed gating** | N/A | Listing grants for others may require **`…PermissionsList`** rights; see **`ResourceGrantViewPolicy`**. |

## BI boards

- **`GET /bi`** (default): `BoardLight` rows with **`permissions`** chips only.
- **`GET /bi?widgets=true`**: Full board graphs serialized like detail (`Dictionary` payload) with **`grants`** + **`permissions`** per board (same as **`GET /bi/{id}`**).
- **`GET /bi/{id}`**, **`POST /bi/{id}/filter`**, board save/update responses, and **`GET /bi/{id}/refresh`**: include **`grants`** and **`permissions`** on the returned `data` object where the controller builds a board dictionary.

Detail read remains gated by **`bi:biBoardDetailsRead`** (see **`BiController.GetBoardDetails`**).

## Enforcement

- **`IResourceAccessEvaluator`** implements JWT + tenant checks + grant checks (when grant rows exist for a resource).
- **`JwtScopeClaims.HasScope`** / **`Has*PermissionAsync`** methods align with governance **`scopeKey`** values (**`bi`**, **`repositories`**, **`connections`**, etc.).

## Controller → primary governance scope (reference)

Use when attaching policies or tracing logs—not every route is enforced yet.

| Area | Typical prefix | Scope key |
|------|----------------|-----------|
| Products | `products` | `products` |
| Workflows | `workflows` | `workflows` |
| BI | `bi` | `bi` |
| Explorer | `explorer` | `explorer` |
| Repository | `repository` | `repositories` |
| Jobs | `jobs` | `jobs` |
| Connections | `connections` | `connections` |
| Users | `users` | `users` |
| Roles | `roles` | `roles` |
| Threads | `threads` | `threads` |
| Companies / company settings | `companies`, company endpoints | `company` |
| Efficiency / dashboards | SignalR, widgets | `efficiency` |
| Governance UX shell | (app route) | `governance` |

Other controllers (`search`, `catalog`, `semantic-views`, internal metadata, etc.) may still use additional scopes not listed in the **governance dictionary** until fully aligned.

## Data migration

To rewrite historical **`Roles.Scopes`** keys and **`ResourceGrantPermissions.PermissionKey`** values after catalog changes, start from [`docs/migrations/governance_catalog_key_rewrite.sql`](./migrations/governance_catalog_key_rewrite.sql), validate on a copy, then extend the CASE lists for any keys still present in your tenant data.

## Related docs

- [`AUTH_SETUP_AND_UI.md`](./AUTH_SETUP_AND_UI.md)

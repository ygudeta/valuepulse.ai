# Two-company isolation suite (local)

Checks that one company can't read or act on another company's data, and that the owner still can.
Company 2 is the owner (user 2). `mkcompany.js` creates **Isolation Test Co** with user **19**, whose role holds every
permission any company-2 role has (the strongest attacker).

```bash
node local-dev/isolation/mkcompany.js                       # once: company 3, role, user 19
TOKEN_USER=2  <token script> $ISO_TOKENS/token_2.txt        # dev access tokens (TokenLive) for both users
TOKEN_USER=19 <token script> $ISO_TOKENS/token_19.txt
ISO_TOKENS=/path/to/tokens python3 local-dev/isolation/iso_suite.py
```

Covers: catalog listing and context listing, table details/semantics/lineage, SQL on another company's table,
removed metadata endpoints, product semantics/ontology (reads and queries), explorer semantics, semantic-view
regeneration, connection test (including that stored secrets are never sent to a new host — `fakepg.py` plays a
PostgreSQL server and reports only the password length), jobs/Airflow, platform services, tenant create/delete,
re-index, dashboards, enterprise search and product chat over the search hub (`iso_hub.mjs`, run from
`web-spa-client-prod` so `@microsoft/signalr` resolves). Uses local data: product 214 (Thrombosis), its
`laboratory` table on connection 20, explorer 27.

## Integrations (service principals)

`integrations_test.py` (same `ISO_TOKENS`): creates an integration with the Business user role, gets tokens at
`/oauth/token` (form and HTTP Basic), checks what it may and may not do (including MCP), that it isn't listed as a
person and doesn't inherit the Everyone team, rotation, immediate revocation, disable/enable, the 10-failure throttle
and deletion. It removes what it creates.

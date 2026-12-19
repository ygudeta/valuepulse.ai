# Connect MariaDB and ClickHouse: catalog, query, profile and dashboards

## User need
Admins and analysts whose data sits in MariaDB or ClickHouse want the same path as for other SQL sources: connect, scan, browse the catalog, query in Explorer, profile a table, build a board and ask PulseIQ, without leaving ValuePulse and without risk of writing to or leaking from the source.

## Journey
Admin (owner) then analyst (--as 15). Test sources: local Docker MariaDB and ClickHouse loaded with BIRD sample tables (e.g. Formula 1, Toxicology).
1. Admin: Data sources > Add connection > choose MariaDB (then repeat for ClickHouse); enter host, port, database, user, password.
2. Click Test connection: success message shows server version. With a wrong host/port the error says in one sentence the host was unreachable (or credentials refused) and a suggested fix.
3. Save, then Scan schemas. The password is stored like other connections (secret store, never shown again).
4. Catalog: browse schemas, tables, columns with types (nullable, decimal precision, array and date types shown correctly).
5. Explorer: pick the connection; run a SELECT in grid mode and in warehouse mode. Identifiers are quoted per dialect (backticks for MariaDB, double quotes or backticks for ClickHouse).
6. Explorer: run `DROP TABLE ...` / `INSERT ...` / `a; b` and see a refusal saying the connection is read-only.
7. Explorer: query a column covered by a masking policy that this dialect cannot enforce; the query is refused and names the policy, the column and why.
8. Profile a table: row count, null %, distinct counts, min/max, top values.
9. Build a board from a query result and save it.
10. PulseIQ: ask a question about the table; the answer shows the SQL, the tables used and a result.
Expected at the end: both engines complete steps 1-10 with the same behaviour; failures are explained plainly.

## Acceptance criteria
Mirrors `.factory/acceptance.json`.

## How this beats the market
1. Read-only is enforced by ValuePulse itself (write, DDL and multi-statement SQL refused in plain words), not left to the customer's database user.
2. If a masking policy cannot be enforced for the dialect, the query is refused and names the policy, column and reason, for people and for PulseIQ alike.
3. One connection leads through test, scan, catalog, profile, Explorer, board and PulseIQ, with unreachable-host errors explained in one sentence with a fix.
4. PulseIQ checks its SQL against the scanned catalog and the dialect's quoting before it runs, shows the SQL, and says which tables it used.
5. Short per-column notes where types behave unusually (nullable, decimal, array, timezone-aware dates) in the grid, profile and board.

## Metric
Share of new MariaDB/ClickHouse connections that reach a saved board within a day of the first successful test; count of refused write and masking-unenforceable queries (shows the guard works); connection-test failures that end in a later success.

## Out of scope
Write-back; lineage extraction; Databricks-backed products; connecting to production databases (local Docker only for tests).

## Risk
Reuses connection secret storage (access to secrets path): risk.sh may flag it; owner approval if so. New NuGet drivers (MySqlConnector for MariaDB, a ClickHouse client) are a dependency change: use `tools/deps-check.sh`. No migrations expected.

## Build notes (A47)
- **MariaDB** reuses the MySQL driver already in the product (MySql.Data), so no new package for it; **ClickHouse** adds `ClickHouse.Client` 7.14.0 (its web interface, port 8123). Both run only SELECT: MariaDB inside `START TRANSACTION READ ONLY` (always rolled back), ClickHouse with the server setting `readonly=2`; both behind the lexical guard (one statement, SELECT/WITH only) that answers a refused statement in plain words.
- **Masking policies per dialect.** A "masking policy" here is a column the catalog classifies as restricted. ValuePulse masks such a column in what it builds itself (ontology rows, drill-downs); it does not rewrite the SQL people or PulseIQ send. Where the database can mask (Snowflake, Databricks, BigQuery, SQL Server, Oracle and Postgres policies) nothing changes. MariaDB and ClickHouse have no column masking (ClickHouse has row policies only), so a query that reads a restricted column of such a source (by name, or with `*`) is refused, naming the policy, the column and the reason. Profiling and quality jobs (platform runs) are not checked.
- Catalog type notes (nullable, exact decimals, arrays, time zones) are saved in the column's comment; ClickHouse keeps the full type (`Nullable(Decimal(12, 2))`, `Array(String)`) as the data type.
- Local test sources: `.factory/a47/docker-compose.yml` (MariaDB on 3308, ClickHouse on 8123) and `.factory/a47/seed-*.sql` (small `factory-test` tables with decimals, NULLs, dates, arrays and a restricted column).

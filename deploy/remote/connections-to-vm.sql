-- Connections copied from a laptop point at the local database containers (127.0.0.1:<published port>).
-- On the VM those databases are the local-* containers (same names as on the laptop). Idempotent.
UPDATE "Connections" c
SET "Resource" = c."Resource" || jsonb_build_object('host', v.host, 'port', v.port)
FROM (VALUES (5434, 'local-postgres', 5432), (3307, 'local-mysql', 3306), (1433, 'local-sqlserver', 1433), (1521, 'local-oracle', 1521))
     AS v(local_port, host, port)
WHERE c."Resource"->>'host' IN ('127.0.0.1', 'localhost')
  AND (c."Resource"->>'port') ~ '^[0-9]+$'
  AND (c."Resource"->>'port')::int = v.local_port;

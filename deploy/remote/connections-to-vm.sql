-- Connections copied from a laptop point at the local database containers (127.0.0.1:<published port>).
-- On the VM those databases are the db-* containers on the internal network. Idempotent.
UPDATE "Connections" c
SET "Resource" = c."Resource" || jsonb_build_object('host', v.host, 'port', v.port)
FROM (VALUES (5434, 'db-postgres', 5432), (3307, 'db-mysql', 3306), (1433, 'db-sqlserver', 1433), (1521, 'db-oracle', 1521))
     AS v(local_port, host, port)
WHERE c."Resource"->>'host' IN ('127.0.0.1', 'localhost')
  AND (c."Resource"->>'port') ~ '^[0-9]+$'
  AND (c."Resource"->>'port')::int = v.local_port;

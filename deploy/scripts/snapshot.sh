#!/usr/bin/env bash
# snapshot.sh: a copy of local development's data for the cloud test environments, in deploy/.out/data/
#   postgres.dump (valuepulse database), arango.tar.gz (graph), qdrant-metadata.snapshot (search index)
. "$(dirname "$0")/common.sh"
DATA="$OUT/data"; mkdir -p "$DATA"; chmod 700 "$OUT" "$DATA"
set -a; . "$LD/.env.services"; set +a
say "Postgres → postgres.dump"
"$DOCKER" run --rm -e PGPASSWORD=postgres -v "$DATA:/out" postgres:17-bookworm \
  pg_dump -h host.lima.internal -p 5433 -U postgres -d valuepulse -Fc --no-owner --no-acl -f /out/postgres.dump
say "ArangoDB → arango.tar.gz"
"$DOCKER" exec vp-arangodb sh -c "rm -rf /tmp/vp-dump && arangodump --server.endpoint tcp://127.0.0.1:8529 --server.username root --server.password \"\$ARANGO_ROOT_PASSWORD\" --server.database ValuePulse --output-directory /tmp/vp-dump --overwrite true --include-system-collections false >/dev/null && tar -C /tmp -czf /tmp/vp-dump.tar.gz vp-dump"
"$DOCKER" cp vp-arangodb:/tmp/vp-dump.tar.gz "$DATA/arango.tar.gz"
# named graph definitions live in the _graphs system collection, which the dump leaves out: keep them separately
"$DOCKER" exec vp-arangodb sh -c 'arangosh --server.endpoint tcp://127.0.0.1:8529 --server.password "$ARANGO_ROOT_PASSWORD" --server.database ValuePulse --quiet --javascript.execute-string "print(JSON.stringify(db._graphs.toArray().map(function(x){return {name:x._key,edgeDefinitions:x.edgeDefinitions,orphanCollections:x.orphanCollections||[]};})))"' > "$DATA/arango-graphs.json"
"$DOCKER" exec vp-arangodb rm -rf /tmp/vp-dump /tmp/vp-dump.tar.gz
say "Qdrant → qdrant-metadata.snapshot"
snap="$(curl -fsS -X POST -H "api-key: $QDRANT_API_KEY" "http://localhost:6333/collections/metadata_collection/snapshots?wait=true" | python3 -c 'import json,sys; print(json.load(sys.stdin)["result"]["name"])')"
curl -fsS -H "api-key: $QDRANT_API_KEY" -o "$DATA/qdrant-metadata.snapshot" "http://localhost:6333/collections/metadata_collection/snapshots/$snap"
curl -fsS -X DELETE -H "api-key: $QDRANT_API_KEY" "http://localhost:6333/collections/metadata_collection/snapshots/$snap" >/dev/null
chmod 600 "$DATA"/*
ls -lh "$DATA" | awk 'NR>1 {print "  " $5 "\t" $9}'

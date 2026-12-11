#!/usr/bin/env bash
# Runs ON the VM (as root). Two ways, chosen by the cloud scripts (scripts/lib-cloud.sh):
#   sudo bash setup.sh --fresh [--samples]
#       a new install with empty databases: installs Docker, clones the repository (REPO_URL @ REPO_REF from
#       ~/.vp-install.env) into /opt/valuepulse/app and runs ./setup.sh --domain there (again on every redeploy;
#       data and generated passwords are kept). --samples also loads the sample databases and runs seed/seed.sh.
#   sudo bash setup.sh --commit <sha> [--fresh-data] [--databases]
#       DATA=snapshot (maintainers): unpacks the bundle into /opt/valuepulse, builds, restores the local-development
#       data on first install, applies database migrations, starts everything. --fresh-data replaces the data with the
#       snapshot again; --databases (re)builds the sample source databases
set -euo pipefail
APP=/opt/valuepulse; HOME_DIR="$(getent passwd "${SUDO_USER:-root}" | cut -d: -f6)"
log() { printf '\n\033[1;34m▸ %s\033[0m\n' "$*"; }
FRESH=0; DBS=0; INSTALL=0; SAMPLES=0
COMMIT=""; REPO_URL="${REPO_URL:-https://github.com/ygudeta/valuepulse.ai.git}"
while [ $# -gt 0 ]; do case "$1" in --fresh) INSTALL=1;; --samples) SAMPLES=1;; --fresh-data) FRESH=1;; --databases) DBS=1;; --commit) COMMIT="$2"; shift;; esac; shift; done

log "Packages (Docker, swap)"
if ! command -v docker >/dev/null; then
  apt-get update -qq && DEBIAN_FRONTEND=noninteractive apt-get install -y -qq docker.io docker-compose-v2 curl jq >/dev/null
  systemctl enable --now docker
fi
if ! swapon --show | grep -q swapfile; then fallocate -l 8G /swapfile && chmod 600 /swapfile && mkswap /swapfile >/dev/null && swapon /swapfile && echo '/swapfile none swap sw 0 0' >> /etc/fstab; fi
sysctl -qw vm.max_map_count=262144 && echo 'vm.max_map_count=262144' > /etc/sysctl.d/90-valuepulse.conf

command -v git >/dev/null || { apt-get update -qq; DEBIAN_FRONTEND=noninteractive apt-get install -y -qq git >/dev/null; }
mkdir -p $APP
# a deploy key only matters for a private repository over SSH
[ -f "$HOME_DIR/.ssh/repo_ro" ] && export GIT_SSH_COMMAND="ssh -i $HOME_DIR/.ssh/repo_ro -o IdentitiesOnly=yes -o StrictHostKeyChecking=accept-new"

if [ "$INSTALL" = 1 ]; then
  set -a; . "$HOME_DIR/.vp-install.env"; set +a
  log "Code: $REPO_URL @ ${REPO_REF:0:12}"
  [ -d $APP/app/.git ] || git clone -q "$REPO_URL" $APP/app
  git -C $APP/app remote set-url origin "$REPO_URL"
  git -C $APP/app fetch -q origin "$REPO_REF" 2>/dev/null || git -C $APP/app fetch -q origin
  git -C $APP/app checkout -q --force FETCH_HEAD
  # WorkIQ editors (document, sheet, deck, PDF): built bundles aren't in git; WORKIQ_EDITORS_URL is a .tar.gz of
  # frontend/public/workiq when you have one
  if [ -n "${WORKIQ_EDITORS_URL:-}" ] && [ ! -d $APP/app/frontend/public/workiq ]; then
    log "WorkIQ editors"; mkdir -p $APP/app/frontend/public && curl -fsSL "$WORKIQ_EDITORS_URL" | tar -xz -C $APP/app/frontend/public
  fi
  cd $APP/app
  args=(--domain "$DOMAIN" --email "$ADMIN_EMAIL" --yes)
  [ -n "${WITH:-}" ] && args+=(--with "$WITH")
  [ "$SAMPLES" = 1 ] || [ "${WITH_SAMPLES:-0}" = 1 ] && args+=(--with-samples)
  bash ./setup.sh up "${args[@]}"
  exit 0
fi

log "Code: GitHub ${COMMIT:0:7}, plus migrations and CollabIQ configuration"
if [ -n "$COMMIT" ]; then
  [ -d $APP/src/.git ] || git clone -q --no-checkout --filter=blob:none "$REPO_URL" $APP/src
  git -C $APP/src fetch -q origin "$COMMIT"
  rm -rf $APP/backend $APP/frontend $APP/deploy $APP/guide
  # guide/: the user guide, built into the web app's Help & docs (commits from before it existed don't have it)
  PATHS="backend frontend deploy"; git -C $APP/src cat-file -e "$COMMIT:guide" 2>/dev/null && PATHS="$PATHS guide"
  # the web image's build context is the repository root; .dockerignore keeps it to frontend/ and guide/
  git -C $APP/src cat-file -e "$COMMIT:.dockerignore" 2>/dev/null && PATHS="$PATHS .dockerignore"
  git -C $APP/src archive --format=tar "$COMMIT" $PATHS | tar -x -C $APP
  tar -xzf "$HOME_DIR/extras.tar.gz" -C $APP
else
  tar -xzf "$HOME_DIR/bundle.tar.gz" -C $APP     # older kits: everything uploaded
fi
mkdir -p $APP/guide   # compose.yml passes it to the web build; empty = Help says the guide isn't included
install -m 600 "$HOME_DIR/.env" $APP/deploy/.env
mkdir -p $APP/deploy/secrets && install -m 600 "$HOME_DIR/appsettings.Production.json" $APP/deploy/secrets/appsettings.Production.json
cd $APP/deploy
# the server compose file and every optional part (older .env files predate these settings)
grep -q '^COMPOSE_FILE=' .env || printf 'COMPOSE_FILE=compose.yml:compose.domain.yml\nCOMPOSE_PROFILES=engines,airflow,collab,samples\n' >> .env
# Caddy needs the consoles' password as a bcrypt hash ($ doubled for compose)
if ! grep -q '^TOOLS_PASSWORD_HASH=' .env; then
  pw="$(grep '^TOOLS_PASSWORD=' .env | cut -d= -f2-)"
  hash="$(docker run --rm caddy:2.8.4 caddy hash-password --plaintext "$pw")"
  echo "TOOLS_PASSWORD_HASH=${hash//\$/\$\$}" >> .env
fi
# CollabIQ mail domain of this environment: accounts copied from development are @collab.local
. ./.env
sed -i "s/@collab\.local/@${MAIL_DOMAIN}/g" collab/mail-config/*.cf
chown -R 5000:5000 collab/mail-config 2>/dev/null || true

log "Build images (first time ~15–25 min)"
docker compose build --parallel

log "Databases"
docker compose up -d postgres arangodb qdrant
. ./.env
for i in $(seq 1 60); do docker exec vp-postgres pg_isready -U valuepulse -q && break; sleep 2; done
for i in $(seq 1 60); do curl -fsS -u "root:$ARANGO_ROOT_PASSWORD" http://$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' vp-arangodb):8529/_api/version >/dev/null 2>&1 && break; sleep 2; done
for i in $(seq 1 60); do docker exec vp-qdrant sh -c 'exit 0' && break; sleep 2; done

if [ ! -f $APP/.data-restored ] || [ $FRESH = 1 ]; then
  if [ -f "$HOME_DIR/data/postgres.dump" ]; then
    log "Restore Postgres (local snapshot)"
    docker cp "$HOME_DIR/data/postgres.dump" vp-postgres:/tmp/postgres.dump
    docker exec vp-postgres pg_restore -U valuepulse -d valuepulse --clean --if-exists --no-owner --no-acl /tmp/postgres.dump || true
    docker exec vp-postgres rm -f /tmp/postgres.dump
    # the environment's mail domain instead of development's @collab.local
    docker exec -i vp-postgres psql -U valuepulse -d valuepulse -q -v ON_ERROR_STOP=1 -v d="@${MAIL_DOMAIN}" <<'SQL'
UPDATE "CollabMailboxes" SET "Address" = replace("Address", '@collab.local', :'d');
UPDATE "CollabMeetings" SET "Attendees" = replace("Attendees"::text, '@collab.local', :'d')::jsonb,
                            "NotesTo" = replace("NotesTo", '@collab.local', :'d');
UPDATE "CollabRecordings" SET "NotesTo" = replace("NotesTo", '@collab.local', :'d');
SQL
    # connections to the laptop's sample databases → the db-* containers here
    docker exec -i vp-postgres psql -U valuepulse -d valuepulse -q -v ON_ERROR_STOP=1 -f - < remote/connections-to-vm.sql
    log "Restore ArangoDB (local snapshot)"
    docker cp "$HOME_DIR/data/arango.tar.gz" vp-arangodb:/tmp/arango.tar.gz
    docker exec vp-arangodb sh -c 'cd /tmp && tar -xzf arango.tar.gz && arangorestore --server.endpoint tcp://127.0.0.1:8529 --server.username root --server.password "$ARANGO_ROOT_PASSWORD" --server.database ValuePulse --create-database true --input-directory /tmp/vp-dump --overwrite true >/dev/null && rm -rf /tmp/vp-dump /tmp/arango.tar.gz'
    if [ -f "$HOME_DIR/data/arango-graphs.json" ]; then
      docker cp "$HOME_DIR/data/arango-graphs.json" vp-arangodb:/tmp/arango-graphs.json; docker cp remote/arango-graphs.js vp-arangodb:/tmp/arango-graphs.js
      docker exec vp-arangodb sh -c 'arangosh --server.endpoint tcp://127.0.0.1:8529 --server.password "$ARANGO_ROOT_PASSWORD" --server.database ValuePulse --quiet --javascript.execute /tmp/arango-graphs.js -- /tmp/arango-graphs.json'
    fi
    # engines registered on a laptop point at localhost; on the VM they are containers
    docker exec vp-arangodb arangosh --server.endpoint tcp://127.0.0.1:8529 --server.password "$ARANGO_ROOT_PASSWORD" --server.database ValuePulse --quiet --javascript.execute-string '
      db._query(`FOR e IN ComposableEngine
        LET ep = SUBSTITUTE(SUBSTITUTE(SUBSTITUTE(e.endpoint, "http://localhost:8088", "http://vp-trino:8080"), "http://127.0.0.1:8088", "http://vp-trino:8080"), "http://localhost:8001", "http://vp-decisioniq:8001")
        FILTER ep != e.endpoint UPDATE e WITH { endpoint: ep } IN ComposableEngine`);' || true
    log "Restore Qdrant (search index)"
    curl -fsS -X POST -H "api-key: $QDRANT_API_KEY" -F "snapshot=@$HOME_DIR/data/qdrant-metadata.snapshot" \
      "http://$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' vp-qdrant):6333/collections/metadata_collection/snapshots/upload?priority=snapshot&wait=true" >/dev/null
  else
    log "No snapshot: empty databases, Arango schema bootstrap"
    docker run --rm --network valuepulse_default -v $APP/deploy/remote:/w -w /w -e ARANGO_URL=http://vp-arangodb:8529 -e ARANGO_ROOT_PASSWORD python:3.12-slim \
      python arango_bootstrap.py || true
  fi
  touch $APP/.data-restored
fi

log "Database migrations"
docker cp remote/migrations.sql vp-postgres:/tmp/migrations.sql
docker exec vp-postgres psql -U valuepulse -d valuepulse -q -v ON_ERROR_STOP=1 -f /tmp/migrations.sql >/dev/null
docker exec vp-postgres rm -f /tmp/migrations.sql

log "Start everything"
docker compose up -d
for i in $(seq 1 90); do docker exec vp-api curl -fsS http://localhost:8080/health >/dev/null 2>&1 && break; sleep 5; done
docker exec vp-api curl -fsS http://localhost:8080/health >/dev/null && echo "API healthy" || { echo "API not healthy yet; last log lines:"; docker logs --tail 30 vp-api; }
if [ ! -f $APP/.dbs-restored ] || [ $DBS = 1 ]; then
  bash remote/load-sample-dbs.sh || echo "Sample databases didn't finish loading; retry: <cloud>.sh databases"
  docker restart vp-api >/dev/null
fi
docker compose ps --format 'table {{.Name}}\t{{.Status}}'

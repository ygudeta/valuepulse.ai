#!/usr/bin/env bash
# Runs ON the VM (as root, from setup.sh): builds the sample source databases the way the laptop did, from the source:
#   BIRD dev set (https://bird-bench.github.io/, dev.zip: 11 databases) → PostgreSQL, MySQL, SQL Server, Oracle via
#   samples/load_bird.py, and the DecisionIQ samples (deterministic seed) via samples/seed_decisioniq.py.
# The containers have the laptop's names and ports (127.0.0.1 only), so both scripts run unchanged. Nothing is uploaded
# from the laptop; the VM downloads dev.zip itself (~330 MB).
#   bash load-sample-dbs.sh
set -euo pipefail
APP=/opt/valuepulse; cd $APP/deploy
HOME_DIR="$(getent passwd "${SUDO_USER:-root}" | cut -d: -f6)"
set -a; . ./.env; set +a
log() { printf '\n\033[1;34m▸ %s\033[0m\n' "$*"; }
wait_for() { local what="$1"; shift; for i in $(seq 1 180); do "$@" >/dev/null 2>&1 && return 0; sleep 5; done; echo "$what didn't become ready"; return 1; }
BIRD_URL="${BIRD_URL:-https://bird-bench.oss-cn-beijing.aliyuncs.com/dev.zip}"
BIRD_MD5="04b4af221c9186361f09b16abfd917ec"   # dev.zip as used on the laptop (dev_20240627)
LDB="$HOME_DIR/local-databases"                # the scripts read <home>/local-databases/.env and bird/…

log "Sample databases: start PostgreSQL, MySQL, SQL Server, Oracle"
docker compose up -d db-postgres db-mysql db-sqlserver db-oracle
SQLCMD="/opt/mssql-tools18/bin/sqlcmd -C -b -S localhost -U sa"
wait_for "PostgreSQL" docker exec local-postgres pg_isready -U "$SRC_PG_USER" -d appdb
wait_for "MySQL" docker exec -e MYSQL_PWD="$SRC_MYSQL_ROOT_PASSWORD" local-mysql mysql -uroot -e "select 1"
wait_for "SQL Server" docker exec -e SQLCMDPASSWORD="$SRC_MSSQL_SA_PASSWORD" local-sqlserver $SQLCMD -Q "select 1"
wait_for "Oracle (first start takes a few minutes)" docker exec local-oracle healthcheck.sh
# like the laptop's init-sqlserver.sql: the application login the loaders map into each database
docker exec -e SQLCMDPASSWORD="$SRC_MSSQL_SA_PASSWORD" local-sqlserver $SQLCMD -Q \
  "IF SUSER_ID(N'$SRC_MSSQL_APP_USER') IS NULL CREATE LOGIN [$SRC_MSSQL_APP_USER] WITH PASSWORD = N'$SRC_MSSQL_APP_PASSWORD', CHECK_POLICY = OFF"

log "Loader environment (the laptop's layout under $LDB)"
mkdir -p "$LDB/schemas/decisioniq" "$LDB/bird/dev/dev_databases" && chmod 700 "$LDB"
umask 077; cat > "$LDB/.env" <<ENV
POSTGRES_USER=$SRC_PG_USER
POSTGRES_PASSWORD=$SRC_PG_PASSWORD
POSTGRES_DB=appdb
MYSQL_ROOT_PASSWORD=$SRC_MYSQL_ROOT_PASSWORD
MYSQL_USER=$SRC_MYSQL_USER
MYSQL_PASSWORD=$SRC_MYSQL_PASSWORD
MYSQL_DATABASE=appdb
MSSQL_SA_PASSWORD=$SRC_MSSQL_SA_PASSWORD
MSSQL_APP_USER=$SRC_MSSQL_APP_USER
MSSQL_APP_PASSWORD=$SRC_MSSQL_APP_PASSWORD
ORACLE_PASSWORD=$SRC_ORACLE_PASSWORD
APP_USER=$SRC_ORACLE_APP_USER
APP_USER_PASSWORD=$SRC_ORACLE_APP_PASSWORD
ENV
umask 022
cp samples/load_bird.py "$LDB/schemas/"; cp samples/seed_decisioniq.py "$LDB/schemas/decisioniq/"
# the scripts set DOCKER_HOST to the laptop's Colima socket: the same path here leads to this Docker
mkdir -p "$HOME_DIR/.colima/default" && ln -sf /var/run/docker.sock "$HOME_DIR/.colima/default/docker.sock"
if [ ! -x $APP/samples-venv/bin/python ]; then
  command -v python3 >/dev/null && python3 -m venv --help >/dev/null 2>&1 || { apt-get update -qq; DEBIAN_FRONTEND=noninteractive apt-get install -y -qq python3-venv unzip >/dev/null; }
  command -v unzip >/dev/null || DEBIAN_FRONTEND=noninteractive apt-get install -y -qq unzip >/dev/null
  python3 -m venv $APP/samples-venv
  $APP/samples-venv/bin/pip install -q psycopg2-binary pymysql python-tds oracledb
fi

log "BIRD dev set"
if [ ! -d "$LDB/bird/dev/dev_databases/dev_databases" ]; then
  curl -fsSL -o /tmp/bird-dev.zip "$BIRD_URL"
  [ "$(md5sum /tmp/bird-dev.zip | cut -d' ' -f1)" = "$BIRD_MD5" ] || { echo "dev.zip checksum differs from the laptop's copy"; exit 1; }
  unzip -q -o /tmp/bird-dev.zip -d "$LDB/bird/dev"
  unzip -q -o "$LDB/bird/dev/dev_20240627/dev_databases.zip" -d "$LDB/bird/dev/dev_databases"
  rm -f /tmp/bird-dev.zip "$LDB/bird/dev/dev_20240627/dev_databases.zip"
fi
echo "  $(ls "$LDB/bird/dev/dev_databases/dev_databases" | grep -vc '^\.' ) databases"

log "Load BIRD into the four engines (load_bird.py, ~20–40 min)"
rm -f "$LDB/bird/load_state.json"
HOME="$HOME_DIR" BIRD_SPLIT=dev $APP/samples-venv/bin/python -u "$LDB/schemas/load_bird.py" 2>&1 | grep -vE "^    (pg|my|ms|ora) " || { echo "load_bird.py failed"; exit 1; }

log "DecisionIQ samples (seed_decisioniq.py)"
HOME="$HOME_DIR" $APP/samples-venv/bin/python -u "$LDB/schemas/decisioniq/seed_decisioniq.py" 2>&1 | tail -5

log "Connections → these databases"
docker exec -i vp-postgres psql -U valuepulse -d valuepulse -q -v ON_ERROR_STOP=1 -f - < remote/connections-to-vm.sql
touch $APP/.dbs-restored

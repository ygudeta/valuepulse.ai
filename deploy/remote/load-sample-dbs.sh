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
if [ ! -x $APP/samples-venv/bin/pip ]; then
  # Ubuntu's python3 can't create environments without python3-venv (ensurepip)
  dpkg -s python3-venv unzip >/dev/null 2>&1 || { apt-get update -qq; DEBIAN_FRONTEND=noninteractive apt-get install -y -qq python3-venv unzip >/dev/null; }
  rm -rf $APP/samples-venv && python3 -m venv $APP/samples-venv
  $APP/samples-venv/bin/pip install -q psycopg2-binary pymysql python-tds oracledb
fi

dir="$(printf "set heading off feedback off pages 0\nselect directory_path from dba_directories where directory_name = 'DATA_PUMP_DIR';\n" | docker exec -i local-oracle sh -c 'sqlplus -s system/"$ORACLE_PASSWORD"@//localhost/FREEPDB1' | tr -d '[:space:]')"
docker exec -u 0 local-oracle sh -c "mkdir -p $dir && chown oracle:oinstall $dir" 2>/dev/null || true

[ -f $APP/.dbs-restored ] && [ ! -f $APP/.bird-loaded ] && touch $APP/.bird-loaded

log "BIRD dev set"
if [ ! -d "$LDB/bird/dev/dev_databases/dev_databases" ]; then
  curl -fsSL -o /tmp/bird-dev.zip "$BIRD_URL"
  [ "$(md5sum /tmp/bird-dev.zip | cut -d' ' -f1)" = "$BIRD_MD5" ] || { echo "dev.zip checksum differs from the laptop's copy"; exit 1; }
  unzip -q -o /tmp/bird-dev.zip -d "$LDB/bird/dev"
  unzip -q -o "$LDB/bird/dev/dev_20240627/dev_databases.zip" -d "$LDB/bird/dev/dev_databases"
  rm -f /tmp/bird-dev.zip "$LDB/bird/dev/dev_20240627/dev_databases.zip"
fi
echo "  $(ls "$LDB/bird/dev/dev_databases/dev_databases" | grep -vc '^\.' ) databases"

if [ -f $APP/.bird-loaded ] && [ "${BIRD_RELOAD:-0}" != 1 ]; then
  log "BIRD already loaded (BIRD_RELOAD=1 reloads it)"
else
  log "Load BIRD into the four engines (load_bird.py, ~20–40 min)"
  rm -f "$LDB/bird/load_state.json"
  HOME="$HOME_DIR" BIRD_SPLIT=dev $APP/samples-venv/bin/python -u "$LDB/schemas/load_bird.py" 2>&1 | grep -vE "^    (pg|my|ms|ora) " || { echo "load_bird.py failed"; exit 1; }
  touch $APP/.bird-loaded
fi

log "DecisionIQ samples (seed_decisioniq.py: airline, crew, supply, retail)"
HOME="$HOME_DIR" $APP/samples-venv/bin/python -u "$LDB/schemas/decisioniq/seed_decisioniq.py" airline crew supply retail 2>&1 | tail -5

# On the laptop the Oracle schemas the connections use were later switched to unquoted (UPPERCASE) table and column
# names; load_bird.py creates quoted mixed-case ones. Do the same here.
ORACLE_UPPER_SCHEMAS="${ORACLE_UPPER_SCHEMAS:-EUROPEAN_FOOTBALL_2 TOXICOLOGY}"
log "Oracle: UPPERCASE names in $ORACLE_UPPER_SCHEMAS (as on the laptop)"
in_list="$(for x in $ORACLE_UPPER_SCHEMAS; do printf "'%s'," "$x"; done | sed 's/,$//')"
docker exec -i local-oracle sh -c 'sqlplus -s system/"$ORACLE_PASSWORD"@//localhost/FREEPDB1' <<SQL
whenever sqlerror exit failure
set feedback off
begin
  for t in (select owner, table_name from dba_tables where owner in ($in_list) and table_name <> upper(table_name)) loop
    execute immediate 'alter table "' || t.owner || '"."' || t.table_name || '" rename to "' || upper(t.table_name) || '"';
  end loop;
  for c in (select c.owner, c.table_name, c.column_name from dba_tab_columns c join dba_tables t on t.owner = c.owner and t.table_name = c.table_name
            where c.owner in ($in_list) and c.column_name <> upper(c.column_name)) loop
    execute immediate 'alter table "' || c.owner || '"."' || c.table_name || '" rename column "' || c.column_name || '" to "' || upper(c.column_name) || '"';
  end loop;
end;
/
SQL

# objects the laptop gained by using the app (scripts/snapshot-extras.sh), applied on top
X="$HOME_DIR/sample-extras"
if [ -d "$X" ]; then
  log "Objects added on the laptop (WorkIQ sheets, DecisionIQ write-backs, views)"
  for f in "$X"/pg-*.dump; do [ -f "$f" ] || continue; db="$(basename "$f" .dump)"; db="${db#pg-}"
    docker cp "$f" local-postgres:/tmp/x.dump
    docker exec local-postgres pg_restore -U "$SRC_PG_USER" -d "$db" --clean --if-exists --no-owner --no-acl /tmp/x.dump || true
    docker exec local-postgres rm -f /tmp/x.dump; echo "  postgres $db"; done
  for f in "$X"/mysql-*.sql.gz; do [ -f "$f" ] || continue; db="$(basename "$f" .sql.gz)"; db="${db#mysql-}"
    gunzip -c "$f" | docker exec -i -e MYSQL_PWD="$SRC_MYSQL_ROOT_PASSWORD" local-mysql mysql -uroot "$db"; echo "  mysql $db"; done
  if [ -f "$X/mssql-vp_extras.bak.gz" ]; then
    MS() { docker exec -i -e SQLCMDPASSWORD="$SRC_MSSQL_SA_PASSWORD" local-sqlserver $SQLCMD "$@"; }
    gunzip -c "$X/mssql-vp_extras.bak.gz" > /tmp/vp_extras.bak; docker exec local-sqlserver mkdir -p /var/opt/mssql/backup
    docker cp /tmp/vp_extras.bak local-sqlserver:/var/opt/mssql/backup/vp_extras.bak; rm -f /tmp/vp_extras.bak
    MS -Q "IF DB_ID('vp_extras') IS NOT NULL DROP DATABASE vp_extras; RESTORE DATABASE vp_extras FROM DISK = N'/var/opt/mssql/backup/vp_extras.bak' WITH MOVE N'vp_extras' TO N'/var/opt/mssql/data/vp_extras.mdf', MOVE N'vp_extras_log' TO N'/var/opt/mssql/data/vp_extras_log.ldf'" >/dev/null
    for t in $(MS -h -1 -W -Q "SET NOCOUNT ON; select name from vp_extras.sys.tables"); do
      db="${t%%__*}"; name="${t#*__}"
      MS -Q "IF OBJECT_ID(N'[$db].dbo.[$name]') IS NOT NULL DROP TABLE [$db].dbo.[$name]; SELECT * INTO [$db].dbo.[$name] FROM vp_extras.dbo.[$t]" >/dev/null
      echo "  sqlserver $db.$name"
    done
    [ -s "$X/mssql-views.sql" ] && MS -i /dev/stdin < "$X/mssql-views.sql" >/dev/null
    MS -Q "DROP DATABASE vp_extras" >/dev/null; docker exec local-sqlserver rm -f /var/opt/mssql/backup/vp_extras.bak
  fi
  if [ -f "$X/oracle-extras.dmp.gz" ]; then
    gunzip -c "$X/oracle-extras.dmp.gz" > /tmp/vp-extras.dmp; docker cp /tmp/vp-extras.dmp "local-oracle:$dir/vp-extras.dmp"; rm -f /tmp/vp-extras.dmp
    docker exec -u 0 local-oracle chown oracle:oinstall "$dir/vp-extras.dmp" 2>/dev/null || docker exec -u 0 local-oracle chmod 644 "$dir/vp-extras.dmp"
    docker exec local-oracle sh -c 'impdp system/"$ORACLE_PASSWORD"@//localhost/FREEPDB1 directory=DATA_PUMP_DIR dumpfile=vp-extras.dmp logfile=vp-extras-imp.log table_exists_action=replace exclude=USER' >/dev/null 2>&1 || true
    docker exec local-oracle tail -1 "$dir/vp-extras-imp.log"
    docker exec -u 0 local-oracle rm -f "$dir/vp-extras.dmp"
  fi
fi

log "Connections → these databases"
docker exec -i vp-postgres psql -U valuepulse -d valuepulse -q -v ON_ERROR_STOP=1 -f - < remote/connections-to-vm.sql
touch $APP/.dbs-restored

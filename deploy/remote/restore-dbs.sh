#!/usr/bin/env bash
# Runs ON the VM (as root, from setup.sh): loads the sample source databases (snapshot-dbs.sh output in ~/dbs) into
# db-postgres, db-mysql, db-sqlserver and db-oracle, then points the copied connections at them.
#   bash restore-dbs.sh <dir with the dumps>
set -euo pipefail
SRC="$1"; cd /opt/valuepulse/deploy
set -a; . ./.env; set +a
log() { printf '\n\033[1;34m▸ %s\033[0m\n' "$*"; }
wait_for() { local what="$1"; shift; for i in $(seq 1 120); do "$@" >/dev/null 2>&1 && return 0; sleep 5; done; echo "$what didn't become ready"; return 1; }

log "Sample databases: start"
docker compose up -d db-postgres db-mysql db-sqlserver db-oracle
SQLCMD="/opt/mssql-tools18/bin/sqlcmd -C -b -S localhost -U sa"
wait_for "PostgreSQL" docker exec db-postgres pg_isready -U "$SRC_PG_USER" -d appdb
wait_for "MySQL" docker exec -e MYSQL_PWD="$SRC_MYSQL_ROOT_PASSWORD" db-mysql mysql -uroot -e "select 1"
wait_for "SQL Server" docker exec -e SQLCMDPASSWORD="$SRC_MSSQL_SA_PASSWORD" db-sqlserver $SQLCMD -Q "select 1"
wait_for "Oracle (first start takes a few minutes)" docker exec db-oracle healthcheck.sh

log "PostgreSQL"
for f in "$SRC"/pg-*.dump; do
  [ -f "$f" ] || continue; d="$(basename "$f" .dump)"; d="${d#pg-}"
  docker exec db-postgres sh -c "dropdb -U \"\$POSTGRES_USER\" --if-exists --force $d && createdb -U \"\$POSTGRES_USER\" $d"
  docker cp "$f" db-postgres:/tmp/db.dump
  docker exec db-postgres pg_restore -U "$SRC_PG_USER" -d "$d" --no-owner --no-acl /tmp/db.dump || true
  docker exec db-postgres rm -f /tmp/db.dump
  echo "  $d: $(docker exec db-postgres psql -U "$SRC_PG_USER" -d "$d" -Atc "select count(*) from information_schema.tables where table_schema not in ('pg_catalog','information_schema')") tables"
done

log "MySQL"
if [ -f "$SRC/mysql.sql.gz" ]; then
  gunzip -c "$SRC/mysql.sql.gz" | docker exec -i -e MYSQL_PWD="$SRC_MYSQL_ROOT_PASSWORD" db-mysql mysql -uroot
  # like the laptop: the application user may read every sample database
  docker exec -e MYSQL_PWD="$SRC_MYSQL_ROOT_PASSWORD" db-mysql mysql -uroot -e "GRANT ALL PRIVILEGES ON *.* TO '$SRC_MYSQL_USER'@'%'; FLUSH PRIVILEGES;"
  docker exec -e MYSQL_PWD="$SRC_MYSQL_ROOT_PASSWORD" db-mysql mysql -uroot -N -e \
    "select concat('  ', table_schema, ': ', count(*), ' tables') from information_schema.tables where table_schema not in ('mysql','sys','performance_schema','information_schema','appdb') group by table_schema"
fi

log "SQL Server"
docker exec db-sqlserver mkdir -p /var/opt/mssql/backup
docker exec -e SQLCMDPASSWORD="$SRC_MSSQL_SA_PASSWORD" db-sqlserver $SQLCMD -Q \
  "IF SUSER_ID(N'$SRC_MSSQL_APP_USER') IS NULL CREATE LOGIN [$SRC_MSSQL_APP_USER] WITH PASSWORD = N'$SRC_MSSQL_APP_PASSWORD', CHECK_POLICY = OFF"
for f in "$SRC"/mssql-*.bak.gz; do
  [ -f "$f" ] || continue; d="$(basename "$f" .bak.gz)"; d="${d#mssql-}"
  gunzip -c "$f" > "/tmp/$d.bak"; docker cp "/tmp/$d.bak" "db-sqlserver:/var/opt/mssql/backup/$d.bak"; rm -f "/tmp/$d.bak"
  docker exec -e SQLCMDPASSWORD="$SRC_MSSQL_SA_PASSWORD" db-sqlserver $SQLCMD -Q "
    IF DB_ID(N'$d') IS NOT NULL ALTER DATABASE [$d] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    RESTORE DATABASE [$d] FROM DISK = N'/var/opt/mssql/backup/$d.bak' WITH REPLACE,
      MOVE N'$d' TO N'/var/opt/mssql/data/$d.mdf', MOVE N'${d}_log' TO N'/var/opt/mssql/data/${d}_log.ldf';
    ALTER DATABASE [$d] SET MULTI_USER;" >/dev/null
  # the database's user came from the laptop: tie it to this server's login, keep it db_owner
  docker exec -e SQLCMDPASSWORD="$SRC_MSSQL_SA_PASSWORD" db-sqlserver $SQLCMD -d "$d" -Q "
    IF USER_ID(N'$SRC_MSSQL_APP_USER') IS NULL CREATE USER [$SRC_MSSQL_APP_USER] FOR LOGIN [$SRC_MSSQL_APP_USER]
    ELSE ALTER USER [$SRC_MSSQL_APP_USER] WITH LOGIN = [$SRC_MSSQL_APP_USER];
    ALTER ROLE db_owner ADD MEMBER [$SRC_MSSQL_APP_USER];" >/dev/null
  docker exec db-sqlserver rm -f "/var/opt/mssql/backup/$d.bak"
  echo "  $d: $(docker exec -e SQLCMDPASSWORD="$SRC_MSSQL_SA_PASSWORD" db-sqlserver $SQLCMD -d "$d" -h -1 -W -Q "SET NOCOUNT ON; select count(*) from sys.tables") tables"
done

log "Oracle"
if [ -f "$SRC/oracle.dmp.gz" ]; then
  ora() { docker exec -i db-oracle sh -c 'sqlplus -s system/"$ORACLE_PASSWORD"@//localhost/FREEPDB1'; }
  dir="$(printf "set heading off feedback off pages 0\nselect directory_path from dba_directories where directory_name = 'DATA_PUMP_DIR';\n" | ora | tr -d '[:space:]')"
  docker exec db-oracle mkdir -p "$dir"
  gunzip -c "$SRC/oracle.dmp.gz" > /tmp/vp-oracle.dmp; docker cp /tmp/vp-oracle.dmp "db-oracle:$dir/vp-oracle.dmp"; rm -f /tmp/vp-oracle.dmp
  docker exec -u 0 db-oracle chown oracle:oinstall "$dir/vp-oracle.dmp" 2>/dev/null || docker exec -u 0 db-oracle chmod 644 "$dir/vp-oracle.dmp"
  docker exec db-oracle sh -c 'impdp system/"$ORACLE_PASSWORD"@//localhost/FREEPDB1 directory=DATA_PUMP_DIR dumpfile=vp-oracle.dmp logfile=vp-oracle-imp.log table_exists_action=replace' >/dev/null 2>&1 || true
  docker exec db-oracle tail -1 "$dir/vp-oracle-imp.log"
  docker exec db-oracle rm -f "$dir/vp-oracle.dmp"
  printf "set heading off feedback off pages 0\nselect '  ' || owner || ': ' || count(*) || ' tables' from dba_tables where owner in ('EUROPEAN_FOOTBALL_2','TOXICOLOGY','SUPPLY_CHAIN') group by owner;\n" | ora
fi

log "Connections → these databases"
docker exec -i vp-postgres psql -U valuepulse -d valuepulse -q -v ON_ERROR_STOP=1 -f - < remote/connections-to-vm.sql
touch /opt/valuepulse/.dbs-restored

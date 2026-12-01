#!/usr/bin/env bash
# snapshot-dbs.sh: the sample source databases that local connections use (BIRD, DecisionIQ samples), from the local
# database containers (~/local-databases: local-postgres, local-mysql, local-sqlserver, local-oracle), into deploy/.out/dbs/
#   pg-<db>.dump, mysql.sql.gz, mssql-<db>.bak.gz, oracle.dmp.gz
# Only the databases/schemas listed below are copied (the local servers hold ~70 GB of other benchmark data).
. "$(dirname "$0")/common.sh"
DBS="$OUT/dbs"; mkdir -p "$DBS"; chmod 700 "$OUT" "$DBS"
LDB="${LOCAL_DATABASES:-$HOME/local-databases}"
set -a; . "$LDB/.env"; set +a

PG_DBS="${PG_DBS:-formula_1 california_schools thrombosis_prediction}"
MYSQL_DBS="${MYSQL_DBS:-superhero student_club debit_card_specializing retail_workforce}"
MSSQL_DBS="${MSSQL_DBS:-codebase_community financial card_games airline_recovery}"
ORACLE_SCHEMAS="${ORACLE_SCHEMAS:-EUROPEAN_FOOTBALL_2,TOXICOLOGY,SUPPLY_CHAIN}"

say "PostgreSQL: $PG_DBS"
for d in $PG_DBS; do
  "$DOCKER" exec local-postgres pg_dump -U "$POSTGRES_USER" -d "$d" -Fc --no-owner --no-acl -f "/tmp/pg-$d.dump"
  "$DOCKER" cp "local-postgres:/tmp/pg-$d.dump" "$DBS/pg-$d.dump"; "$DOCKER" exec local-postgres rm -f "/tmp/pg-$d.dump"
done

say "MySQL: $MYSQL_DBS"
"$DOCKER" exec local-mysql sh -c "MYSQL_PWD=\"\$MYSQL_ROOT_PASSWORD\" mysqldump -uroot --single-transaction --routines --triggers --events --set-gtid-purged=OFF --databases $MYSQL_DBS 2>/dev/null | gzip -c > /tmp/mysql.sql.gz"
"$DOCKER" cp local-mysql:/tmp/mysql.sql.gz "$DBS/mysql.sql.gz"; "$DOCKER" exec local-mysql rm -f /tmp/mysql.sql.gz

say "SQL Server: $MSSQL_DBS"
[ -f "$OUT/tools/sqlrun/sqlrun.dll" ] || dotnet build "$DEPLOY/tools/sqlrun" -v q -nologo -o "$OUT/tools/sqlrun" >/dev/null
"$DOCKER" exec local-sqlserver mkdir -p /var/opt/mssql/backup
for d in $MSSQL_DBS; do
  echo "BACKUP DATABASE [$d] TO DISK = N'/var/opt/mssql/backup/$d.bak' WITH COPY_ONLY, INIT, FORMAT" |
    MSSQL_CS="Server=127.0.0.1,1433;User Id=sa;Password=$MSSQL_SA_PASSWORD;TrustServerCertificate=true;Encrypt=false" dotnet "$OUT/tools/sqlrun/sqlrun.dll" >/dev/null
  "$DOCKER" cp "local-sqlserver:/var/opt/mssql/backup/$d.bak" "$DBS/mssql-$d.bak"
  "$DOCKER" exec local-sqlserver rm -f "/var/opt/mssql/backup/$d.bak"
done

say "Oracle: $ORACLE_SCHEMAS"
"$DOCKER" exec local-oracle sh -c "expdp system/\"\$ORACLE_PASSWORD\"@//localhost/FREEPDB1 schemas=$ORACLE_SCHEMAS directory=DATA_PUMP_DIR dumpfile=vp-oracle.dmp logfile=vp-oracle-exp.log reuse_dumpfiles=y" >/dev/null 2>&1 || true
dir="$("$DOCKER" exec local-oracle sh -c 'echo "set heading off feedback off pages 0
select directory_path from dba_directories where directory_name = '"'"'DATA_PUMP_DIR'"'"';" | sqlplus -s system/"$ORACLE_PASSWORD"@//localhost/FREEPDB1' | tr -d '[:space:]')"
"$DOCKER" exec local-oracle tail -2 "$dir/vp-oracle-exp.log" | grep -q "successfully completed" || { "$DOCKER" exec local-oracle tail -20 "$dir/vp-oracle-exp.log"; die "Oracle export failed"; }
"$DOCKER" cp "local-oracle:$dir/vp-oracle.dmp" "$DBS/oracle.dmp"; "$DOCKER" exec local-oracle rm -f "$dir/vp-oracle.dmp" "$dir/vp-oracle-exp.log"

say "Compressing"
gzip -f -1 "$DBS"/*.bak "$DBS/oracle.dmp"
say "Sample databases in deploy/.out/dbs: $(du -sh "$DBS" | cut -f1)"

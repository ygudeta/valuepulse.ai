#!/usr/bin/env bash
# snapshot-extras.sh: objects the laptop's sample databases gained by using the app (WorkIQ sheets saved to a database,
# DecisionIQ write-backs, test views …). The VM rebuilds the sample databases from the source (load-sample-dbs.sh); these
# can't be rebuilt that way, so they are copied (a few MB) into deploy/.out/sample-extras/ and applied after the load.
# The lists below are what differed on 2026-12-01; add to them when the laptop gains more.
. "$(dirname "$0")/common.sh"
X="$OUT/sample-extras"; rm -rf "$X"; mkdir -p "$X"; chmod 700 "$OUT" "$X"
LDB="${LOCAL_DATABASES:-$HOME/local-databases}"
set -a; . "$LDB/.env"; set +a

PG_EXTRAS="${PG_EXTRAS:-formula_1:daily_flight_performance,vp_sheet_flights,vp_wb_fast_laps,vp_wb_laps,vp_wb_laps_tbl}"
MYSQL_EXTRAS="${MYSQL_EXTRAS:-debit_card_specializing:vp_sheet_flights,vp_wb_consumption retail_workforce:diq_shift_roster,vp_lineage_test_view,vp_lineage_test_view2}"
MSSQL_EXTRAS="${MSSQL_EXTRAS:-financial:vp_sheet_flights,vp_wb_trans_tbl,vp_wb_trans airline_recovery:diq_crew_plan}"
ORACLE_EXTRAS="${ORACLE_EXTRAS:-SUPPLY_CHAIN:DIQ_SUPPLY_PRODUCTION,SUPPLY_POLICY EUROPEAN_FOOTBALL_2:VP_SHEET_FLIGHTS,VP_WB_RATINGS}"

say "PostgreSQL"
for spec in $PG_EXTRAS; do
  db="${spec%%:*}"; args=""
  for t in $(echo "${spec#*:}" | tr , ' '); do args="$args -t $t"; done
  "$DOCKER" exec local-postgres sh -c "pg_dump -U \"\$POSTGRES_USER\" -d $db -Fc --no-owner --no-acl $args" > "$X/pg-$db.dump"
done

say "MySQL"
for spec in $MYSQL_EXTRAS; do
  db="${spec%%:*}"; tables="$(echo "${spec#*:}" | tr , ' ')"
  "$DOCKER" exec local-mysql sh -c "MYSQL_PWD=\"\$MYSQL_ROOT_PASSWORD\" mysqldump -uroot --single-transaction --set-gtid-purged=OFF $db $tables 2>/dev/null" | gzip -c > "$X/mysql-$db.sql.gz"
done

say "SQL Server (copied into one backup: vp_extras)"
PY="$OUT/tools/py/bin/python"
[ -x "$PY" ] || { python3 -m venv "$OUT/tools/py" && "$OUT/tools/py/bin/pip" install -q python-tds; }
"$DOCKER" exec -u 0 local-sqlserver sh -c 'mkdir -p /var/opt/mssql/backup && chown mssql /var/opt/mssql/backup' 2>/dev/null || true
MSSQL_EXTRAS="$MSSQL_EXTRAS" X="$X" "$PY" -I - <<'PY'
import os, pytds
c = pytds.connect(server="127.0.0.1", port=1433, user="sa", password=os.environ["MSSQL_SA_PASSWORD"], database="master", autocommit=True)
cur = c.cursor()
cur.execute("IF DB_ID('vp_extras') IS NOT NULL DROP DATABASE vp_extras; CREATE DATABASE vp_extras")
views = []
for spec in os.environ["MSSQL_EXTRAS"].split():
    db, names = spec.split(":", 1)
    for n in names.split(","):
        cur.execute(f"select type from [{db}].sys.objects where name = %s", (n,))
        kind = cur.fetchone()[0].strip()
        if kind == "V":
            cur.execute(f"select definition from [{db}].sys.sql_modules where object_id = OBJECT_ID(%s)", (f"[{db}].dbo.[{n}]",))
            views.append((db, cur.fetchone()[0]))
        else:
            cur.execute(f"SELECT * INTO vp_extras.dbo.[{db}__{n}] FROM [{db}].dbo.[{n}]")
cur.execute("BACKUP DATABASE vp_extras TO DISK = N'/var/opt/mssql/backup/vp_extras.bak' WITH COPY_ONLY, INIT, FORMAT")
cur.execute("DROP DATABASE vp_extras")
with open(os.path.join(os.environ["X"], "mssql-views.sql"), "w") as f:
    for db, d in views:
        f.write(f"USE [{db}]\nGO\n{d}\nGO\n")
PY
"$DOCKER" cp local-sqlserver:/var/opt/mssql/backup/vp_extras.bak "$X/mssql-vp_extras.bak"
"$DOCKER" exec local-sqlserver rm -f /var/opt/mssql/backup/vp_extras.bak
gzip -f "$X/mssql-vp_extras.bak"

say "Oracle"
{ echo "directory=DATA_PUMP_DIR dumpfile=vp-extras.dmp logfile=vp-extras-exp.log reuse_dumpfiles=y"
  printf 'schemas='; for spec in $ORACLE_EXTRAS; do printf '%s,' "${spec%%:*}"; done | sed 's/,$/\n/'
  all="$(for spec in $ORACLE_EXTRAS; do echo "${spec#*:}" | tr , '\n'; done | sed "s/.*/'&'/" | paste -sd, -)"
  echo "include=TABLE:\"IN ($all)\""; echo "include=VIEW:\"IN ($all)\""; } > "$X/oracle-exp.par"
"$DOCKER" cp "$X/oracle-exp.par" local-oracle:/tmp/vp-extras.par
"$DOCKER" exec local-oracle sh -c 'expdp system/"$ORACLE_PASSWORD"@//localhost/FREEPDB1 parfile=/tmp/vp-extras.par' >/dev/null 2>&1 || true
dir="$(printf "set heading off feedback off pages 0\nselect directory_path from dba_directories where directory_name = 'DATA_PUMP_DIR';\n" | "$DOCKER" exec -i local-oracle sh -c 'sqlplus -s system/"$ORACLE_PASSWORD"@//localhost/FREEPDB1' | tr -d '[:space:]')"
"$DOCKER" exec local-oracle tail -1 "$dir/vp-extras-exp.log" | grep -q "successfully completed" || { "$DOCKER" exec local-oracle tail -15 "$dir/vp-extras-exp.log"; die "Oracle export failed"; }
"$DOCKER" cp "local-oracle:$dir/vp-extras.dmp" "$X/oracle-extras.dmp"; "$DOCKER" exec -u 0 local-oracle rm -f "$dir/vp-extras.dmp" "$dir/vp-extras-exp.log" /tmp/vp-extras.par
rm -f "$X/oracle-exp.par"; gzip -f "$X/oracle-extras.dmp"

say "Sample extras in deploy/.out/sample-extras: $(du -sh "$X" | cut -f1)"

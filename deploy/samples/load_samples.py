#!/usr/bin/env python3
"""Loads the sample source databases for setup.sh --with-samples. Runs in the samples-loader container (compose profile
"tools") on the compose network, so it needs nothing on the host but Docker.

  1. waits for the sample engines (PostgreSQL, MySQL, SQL Server, Oracle: compose profile "samples")
  2. downloads the BIRD dev set (https://bird-bench.github.io/, dev.zip, ~330 MB, checksum-checked) into /samples
  3. load_bird.py: the 11 BIRD dev databases into each engine
  4. seed_decisioniq.py: the DecisionIQ samples (airline + crew on SQL Server, supply chain on Oracle, retail on MySQL)

Environment (set by compose from deploy/.env): SAMPLE_ENGINES (comma list, default all four), BIRD_ONLY (one database
id, for a quick test), BIRD_URL, the SAMPLES_* addresses and the engine passwords.
"""
from __future__ import annotations

import hashlib
import os
import subprocess
import sys
import time
import urllib.request
import zipfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
BASE = Path(os.environ.get("VP_SAMPLES_DIR", "/samples"))
BIRD_URL = os.environ.get("BIRD_URL") or "https://bird-bench.oss-cn-beijing.aliyuncs.com/dev.zip"
BIRD_MD5 = "04b4af221c9186361f09b16abfd917ec"  # dev.zip, dev_20240627
ENGINES = [e.strip() for e in (os.environ.get("SAMPLE_ENGINES") or "postgres,mysql,sqlserver,oracle").split(",") if e.strip()]
E = os.environ


def say(msg: str) -> None:
    print(f"\n▸ {msg}", flush=True)


def addr(var: str) -> tuple[str, int]:
    host, _, port = E[var].rpartition(":")
    return host, int(port)


def wait(name: str, probe, minutes: int = 15) -> None:
    deadline = time.time() + minutes * 60
    last = None
    while time.time() < deadline:
        try:
            probe()
            print(f"  {name} ready", flush=True)
            return
        except Exception as e:  # noqa: BLE001 - any failure means "not yet"
            last = e
            time.sleep(5)
    raise SystemExit(f"{name} did not become ready: {last}")


def probe_postgres():
    import psycopg2
    h, p = addr("SAMPLES_PG")
    psycopg2.connect(host=h, port=p, user=E["POSTGRES_USER"], password=E["POSTGRES_PASSWORD"], dbname="appdb", connect_timeout=5).close()


def probe_mysql():
    import pymysql
    h, p = addr("SAMPLES_MYSQL")
    pymysql.connect(host=h, port=p, user="root", password=E["MYSQL_ROOT_PASSWORD"], connect_timeout=5).close()


def probe_sqlserver():
    import pytds
    h, p = addr("SAMPLES_MSSQL")
    pytds.connect(server=h, port=p, user="sa", password=E["MSSQL_SA_PASSWORD"], login_timeout=5).close()


def probe_oracle():
    import oracledb
    h, p = addr("SAMPLES_ORACLE")
    oracledb.connect(user="SYSTEM", password=E["ORACLE_PASSWORD"], dsn=f"{h}:{p}/FREEPDB1").close()


def sqlserver_app_login():
    """The login the loaders map into each SQL Server database (like the laptop's init-sqlserver.sql)."""
    import pytds
    h, p = addr("SAMPLES_MSSQL")
    user, pw = E.get("MSSQL_APP_USER", "appuser"), E["MSSQL_APP_PASSWORD"].replace("'", "''")
    with pytds.connect(server=h, port=p, user="sa", password=E["MSSQL_SA_PASSWORD"], autocommit=True) as c:
        c.cursor().execute(f"IF SUSER_ID(N'{user}') IS NULL CREATE LOGIN [{user}] WITH PASSWORD = N'{pw}', CHECK_POLICY = OFF")


def md5(path: Path) -> str:
    h = hashlib.md5()
    with path.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def fetch_bird() -> None:
    root = BASE / "bird" / "dev"
    dbs = root / "dev_databases" / "dev_databases"
    if dbs.is_dir() and any(dbs.iterdir()):
        print(f"  BIRD dev set already here ({sum(1 for d in dbs.iterdir() if d.is_dir())} databases)")
        return
    root.mkdir(parents=True, exist_ok=True)
    zpath = BASE / "bird-dev.zip"
    if not zpath.exists() or md5(zpath) != BIRD_MD5:
        print(f"  downloading {BIRD_URL} (~330 MB)", flush=True)
        tmp = zpath.with_suffix(".part")
        urllib.request.urlretrieve(BIRD_URL, tmp)
        tmp.rename(zpath)
    digest = md5(zpath)
    if digest != BIRD_MD5:
        zpath.unlink(missing_ok=True)
        raise SystemExit(f"dev.zip checksum {digest} is not the expected {BIRD_MD5}")
    with zipfile.ZipFile(zpath) as z:
        z.extractall(root)
    inner = next(root.glob("dev_*/dev_databases.zip"))
    with zipfile.ZipFile(inner) as z:
        z.extractall(root / "dev_databases")
    inner.unlink()
    zpath.unlink()
    print(f"  {sum(1 for d in dbs.iterdir() if d.is_dir())} databases", flush=True)


def run(script: str, *args: str) -> None:
    r = subprocess.run([sys.executable, "-u", str(HERE / script), *args], env={**E, "VP_SAMPLES_DIR": str(BASE)})
    if r.returncode:
        raise SystemExit(f"{script} failed ({r.returncode})")


def main() -> None:
    BASE.mkdir(parents=True, exist_ok=True)
    say(f"Sample engines: {', '.join(ENGINES)}")
    probes = {"postgres": probe_postgres, "mysql": probe_mysql, "sqlserver": probe_sqlserver, "oracle": probe_oracle}
    for e in ENGINES:
        wait(e, probes[e], minutes=20 if e == "oracle" else 10)
    if "sqlserver" in ENGINES:
        sqlserver_app_login()

    say("BIRD dev set")
    fetch_bird()
    say("Load BIRD into the engines (load_bird.py; all four engines take 20-40 min, Oracle is the slowest)")
    run("load_bird.py", *ENGINES)

    parts = [p for p, e in (("airline", "sqlserver"), ("crew", "sqlserver"), ("supply", "oracle"), ("retail", "mysql")) if e in ENGINES]
    if parts:
        say(f"DecisionIQ samples ({', '.join(parts)})")
        run("seed_decisioniq.py", *parts)
    say("Sample databases loaded")


if __name__ == "__main__":
    main()

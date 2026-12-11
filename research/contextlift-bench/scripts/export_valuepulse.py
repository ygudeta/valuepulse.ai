"""Turn raw ValuePulse semantic-model exports into SQLite-ready context for arms C3/C4 (fixed, disclosed policy).

Input: one YAML per BIRD database, exported from ValuePulse's 360 products exactly as its SQL generator builds it
(question-independent; the products live on Postgres / MySQL / SQL Server / Oracle copies of the BIRD databases).

Policy, applied mechanically and nothing else:
1. Strip the engine's catalog/schema prefix from table names (`financial.dbo.account` -> `account`).
2. Replace internal table IDs with table names (`target_table: <hash>` -> `target_table: disp`; `table_id` lines dropped).
3. Translate each `expr` / `logic` / join `condition` from the source dialect to SQLite with sqlglot. Each expression is
   test-run against the native SQLite table (`SELECT <expr> FROM <table> LIMIT 1`): the translation is kept if it runs,
   else the original if that runs, else the translation (counted as invalid). Content is never added or annotated.
Outputs contexts/valuepulse/<db>.md (the context text), raw/<db>.yaml (untouched export) and manifest.json (checksums,
products, engines, validity counts).

    uv run python scripts/export_valuepulse.py <raw-export-folder> [output folder name, default valuepulse]
"""
import hashlib
import json
import re
import shutil
import sqlite3
import sys
from pathlib import Path

import sqlglot

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "src"))
from vpbench import config, data  # noqa: E402

PRODUCTS = {"formula_1": 136, "superhero": 147, "codebase_community": 156, "financial": 165, "student_club": 174,
            "european_football_2": 182, "card_games": 189, "debit_card_specializing": 195, "toxicology": 200,
            "california_schools": 204, "thrombosis_prediction": 208}
ENGINE = {"postgresql": "postgres", "mysql": "mysql", "mssql": "tsql", "oracledb": "oracle"}
OUT = config.CONTEXTS / "valuepulse"
LINE = re.compile(r'^(\s*(?:-\s+)?)(expr|logic|condition): "(.*)"\s*$')


def sqlite_tables(db):
    con = sqlite3.connect(f"file:{data.db_path(db)}?mode=ro", uri=True)
    try:
        return {r[0].lower(): r[0] for r in con.execute("select name from sqlite_master where type='table'")}
    finally:
        con.close()


def runs(db, table, expr, kind):
    if kind == "condition":
        sql = f'SELECT 1 FROM "{table}" {expr} LIMIT 1'
    else:
        sql = f'SELECT {expr} FROM "{table}" LIMIT 1'
    con = sqlite3.connect(f"file:{data.db_path(db)}?mode=ro", uri=True)
    try:
        con.execute(sql).fetchall()
        return True
    except Exception:
        return False
    finally:
        con.close()


def translate(expr, kind, dialect):
    try:
        if kind == "condition":  # "LEFT JOIN t ON a = b": translate inside a dummy statement, then cut it back out
            out = sqlglot.transpile(f"SELECT 1 FROM x {expr}", read=dialect, write="sqlite")[0]
            return out.split(" FROM x ", 1)[1] if " FROM x " in out else expr
        return sqlglot.transpile(f"SELECT {expr}", read=dialect, write="sqlite")[0][len("SELECT "):]
    except Exception:
        return expr


def convert(db, text, engine):
    dialect = ENGINE[engine]
    names = sqlite_tables(db)
    prefixes = {m.rsplit(".", 1)[0] + "." for m in re.findall(r"table_name: (\S+)", text) if "." in m}
    ids = {}
    for m in re.finditer(r"table_name: (\S+)\n\s+table_id: (\S+)", text):
        ids[m.group(2)] = names.get(m.group(1).rsplit(".", 1)[-1].lower(), m.group(1).rsplit(".", 1)[-1])
    for p in sorted(prefixes, key=len, reverse=True):
        text = text.replace(p, "")
    text = re.sub(r"(table_name: )(\S+)", lambda m: m.group(1) + names.get(m.group(2).lower(), m.group(2)), text)
    text = re.sub(r"\n\s+table_id: \S+", "", text)
    text = re.sub(r"(target_table: )(\S+)", lambda m: m.group(1) + ids.get(m.group(2), m.group(2)), text)
    stats = {"expressions": 0, "translated": 0, "valid_sqlite": 0, "invalid_sqlite": 0}
    out, table = [], None
    for line in text.splitlines():
        t = re.match(r"\s*-\s+table_name: (\S+)", line)
        if t:
            table = t.group(1)
        m = LINE.match(line)
        if m and table:
            indent, kind, expr = m.groups()
            expr_un = expr.replace('\\"', '"')
            new = translate(expr_un, kind, dialect)
            stats["expressions"] += 1
            if runs(db, table, new, kind):
                chosen, ok = new, True
            elif runs(db, table, expr_un, kind):
                chosen, ok = expr_un, True
            else:
                chosen, ok = new, False
            stats["translated"] += chosen != expr_un
            stats["valid_sqlite" if ok else "invalid_sqlite"] += 1
            line = f'{indent}{kind}: "{chosen.replace(chr(34), chr(92) + chr(34))}"'
        out.append(line)
    return "\n".join(out) + "\n", stats


def main(src, out_name="valuepulse"):
    global OUT
    OUT = config.CONTEXTS / out_name
    src = Path(src)
    log = {l.split()[0]: l.split()[4].rstrip(":") for l in (src / "_log.txt").read_text().splitlines()}
    (OUT / "raw").mkdir(parents=True, exist_ok=True)
    manifest = {"policy": __doc__.split("Policy, applied mechanically and nothing else:")[1].split("Outputs")[0].strip(),
                "sqlglot": sqlglot.__version__, "databases": {}}
    for db, pid in PRODUCTS.items():
        raw = (src / f"{db}.yaml").read_text()
        shutil.copy(src / f"{db}.yaml", OUT / "raw" / f"{db}.yaml")
        text, stats = convert(db, raw, log[db])
        (OUT / f"{db}.md").write_text(text)
        manifest["databases"][db] = {"product_id": pid, "engine": log[db], "raw_sha256": hashlib.sha256(raw.encode()).hexdigest(),
                                     "context_sha256": hashlib.sha256(text.encode()).hexdigest(), "raw_chars": len(raw),
                                     "context_chars": len(text), **stats}
        print(f"{db:24} {log[db]:10} {len(text):6} chars  exprs {stats['expressions']:4}  translated {stats['translated']:4}  "
              f"valid {stats['valid_sqlite']:4}  invalid {stats['invalid_sqlite']:3}")
    (OUT / "manifest.json").write_text(json.dumps(manifest, indent=1))


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2] if len(sys.argv) > 2 else "valuepulse")

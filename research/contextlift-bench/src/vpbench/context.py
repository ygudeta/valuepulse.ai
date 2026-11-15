"""Context arms C0-C4. Each arm is a deterministic text per database; its SHA-256 goes into every record.

C0  schema (CREATE TABLE statements as stored in the SQLite file)
C1  C0 + BIRD's released table/column descriptions
C2  C1 + generic automated profiling (types, null rates, distinct counts, ranges, frequent values)
C3  C1 + exported ValuePulse context (contexts/valuepulse/<db>.md, produced by the export step)
C4  C0 + exported ValuePulse context, without BIRD descriptions
A trailing "m" (C2m, C3m, C4m) trims the arm to the size of C1 for the same database: the budget-matched view.

No arm reads questions, evidence or gold SQL: context is built from the database and its released descriptions only.
"""
import csv
import hashlib
import io
import json
import sqlite3
from functools import lru_cache

from . import config, data

PROFILE_TOP = 5
PROFILE_MAX_DISTINCT_FOR_TOP = 50
VALUE_CHARS = 40


def _read_text(path):
    raw = path.read_bytes()
    for enc in ("utf-8-sig", "cp1252"):
        try:
            return raw.decode(enc)
        except UnicodeDecodeError:
            continue
    return raw.decode("utf-8", errors="replace")


def _ro(db_id):
    return sqlite3.connect(f"file:{data.db_path(db_id)}?mode=ro", uri=True)


@lru_cache(maxsize=None)
def schema(db_id):
    con = _ro(db_id)
    try:
        ddl = [r[0].strip() + ";" for r in con.execute(
            "select sql from sqlite_master where type = 'table' and name not like 'sqlite_%' and sql is not null order by name")]
    finally:
        con.close()
    return "\n\n".join(ddl)


@lru_cache(maxsize=None)
def descriptions(db_id):
    folder = config.DB_DIR / db_id / "database_description"
    parts = []
    for path in sorted(folder.glob("*.csv")):
        lines = [f"Table {path.stem}:"]
        for row in csv.DictReader(io.StringIO(_read_text(path))):
            row = {(k or "").strip(): " ".join((v or "").split()) for k, v in row.items()}
            col = row.get("original_column_name", "")
            bits = [b for b in (row.get("column_name"), row.get("column_description")) if b and b != col]
            text = "; ".join(dict.fromkeys(bits))
            fmt = row.get("data_format")
            val = row.get("value_description")
            line = f"- {col}" + (f" ({fmt})" if fmt else "") + (f": {text}" if text else "") + (f" | values: {val}" if val else "")
            lines.append(line)
        parts.append("\n".join(lines))
    return "\n\n".join(parts)


def _quote(name):
    return '"' + name.replace('"', '""') + '"'


def _short(v):
    s = str(v)
    return s if len(s) <= VALUE_CHARS else s[:VALUE_CHARS] + "…"


@lru_cache(maxsize=None)
def profile(db_id):
    cache = config.CONTEXTS / "cache" / f"profile-{db_id}.txt"
    if cache.exists():
        return cache.read_text()
    con = _ro(db_id)
    con.text_factory = lambda b: b.decode(errors="replace")
    out = []
    try:
        tables = [r[0] for r in con.execute("select name from sqlite_master where type = 'table' and name not like 'sqlite_%' order by name")]
        for t in tables:
            n = con.execute(f"select count(*) from {_quote(t)}").fetchone()[0]
            out.append(f"Table {t}: {n} rows")
            for cid, col, typ, *_ in con.execute(f"pragma table_info({_quote(t)})").fetchall():
                q = _quote(col)
                nulls, distinct, lo, hi = con.execute(
                    f"select sum({q} is null or {q} = ''), count(distinct {q}), min({q}), max({q}) from {_quote(t)}").fetchone()
                line = f"- {col} {typ or ''}: {round(100 * (nulls or 0) / n, 1) if n else 0}% empty, {distinct} distinct"
                if distinct and distinct <= PROFILE_MAX_DISTINCT_FOR_TOP:
                    top = con.execute(f"select {q}, count(*) c from {_quote(t)} where {q} is not null group by 1 order by c desc limit {PROFILE_TOP}").fetchall()
                    line += "; top: " + ", ".join(f"{_short(v)} ({c})" for v, c in top)
                elif lo is not None:
                    line += f"; range {_short(lo)} .. {_short(hi)}"
                out.append(line)
            out.append("")
    finally:
        con.close()
    text = "\n".join(out).strip()
    cache.parent.mkdir(parents=True, exist_ok=True)
    cache.write_text(text)
    return text


# ValuePulse context variants: folder per arm suffix ("" = the Nov 13 export used in the main study)
VP_FOLDERS = {"": "valuepulse", "n": "valuepulse-control", "v": "valuepulse-values",
              # profile-informed rebuild (Nov 14): classic order, profile-first, lean
              "c": "valuepulse-classic", "p": "valuepulse-profile-first", "l": "valuepulse-lean",
              # BIRD descriptions as person-certified ValuePulse descriptions; profile, dimensions, measures, joins
              "x": "valuepulse-certified"}


def valuepulse(db_id, variant=""):
    path = config.CONTEXTS / VP_FOLDERS[variant] / f"{db_id}.md"
    if not path.exists():
        raise FileNotFoundError(f"ValuePulse context not exported yet: {path} (run the export step)")
    return path.read_text()


def _section(title, body):
    return f"## {title}\n{body}"


def build(arm, db_id):
    """Arms: C0-C4; suffix n/v picks a ValuePulse variant for C3/C4 (control / with value dictionaries); suffix m = size-matched."""
    matched = arm.endswith("m")
    base = arm[:-1] if matched else arm
    variant = ""
    if base[-1:] in ("n", "v", "c", "p", "l", "x") and base[:-1] in ("C3", "C4"):
        base, variant = base[:-1], base[-1]
    s = [_section("Schema", schema(db_id))]
    if base in ("C1", "C2", "C3"):
        s.append(_section("Column descriptions", descriptions(db_id)))
    if base == "C2":
        s.append(_section("Data profile", profile(db_id)))
    if base in ("C3", "C4"):
        s.append(_section("Business context", valuepulse(db_id, variant)))
    if base not in config.ARMS:
        raise ValueError(f"unknown arm {arm}")
    text = "\n\n".join(s)
    if matched:
        text = trim(text, len(build("C1", db_id)))
    return text


def trim(text, budget):
    """Fixed trimming policy: keep whole lines in order until the character budget; the schema always comes first."""
    if len(text) <= budget:
        return text
    out, used = [], 0
    for line in text.splitlines(keepends=True):
        if used + len(line) > budget:
            break
        out.append(line)
        used += len(line)
    return "".join(out).rstrip() + "\n[context trimmed to budget]"


def fingerprint(text):
    return hashlib.sha256(text.encode()).hexdigest()


def sizes():
    """Characters per arm per database (offline, for the manifest)."""
    res = {}
    for db in data.databases():
        res[db] = {}
        for arm in ("C0", "C1", "C2"):
            res[db][arm] = len(build(arm, db))
    return json.loads(json.dumps(res))

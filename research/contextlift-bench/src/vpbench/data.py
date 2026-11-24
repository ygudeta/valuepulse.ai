"""BIRD dev loading with gold isolation.

`questions()` returns what a model may see (no SQL). Only `evaluate.py` calls `gold_sql()`.
"""
import hashlib
import json
from functools import lru_cache

from . import config

PUBLIC_FIELDS = ("question_id", "db_id", "question", "evidence", "difficulty")


def sha256(path, chunk=1 << 20):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        while b := f.read(chunk):
            h.update(b)
    return h.hexdigest()


@lru_cache(maxsize=1)
def _dev():
    data = json.loads(config.DEV_JSON.read_text())
    if not sha256(config.DEV_JSON).startswith(config.DEV_JSON_SHA256_PREFIX):
        raise RuntimeError("dev.json checksum does not match the pinned BIRD release")
    return {q["question_id"]: q for q in data}


def questions():
    return [{k: q[k] for k in PUBLIC_FIELDS} for q in _dev().values()]


def question(qid):
    q = _dev()[qid]
    return {k: q[k] for k in PUBLIC_FIELDS}


def gold_sql(qid):  # evaluator only
    return _dev()[qid]["SQL"]


def db_path(db_id):
    return config.DB_DIR / db_id / f"{db_id}.sqlite"


def databases():
    return sorted({q["db_id"] for q in _dev().values()})

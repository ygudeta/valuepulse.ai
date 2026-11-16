import importlib.util
import json
import sqlite3

import pytest

from vpbench import config, context, data, evaluate, ledger, prompt, providers, runner, scrub, splits


def _norm(s):
    return " ".join(s.lower().split())


# --- gold isolation -------------------------------------------------------------------------------------------------

def test_split_files_have_no_sql():
    for name in ("smoke", "pilot", "final"):
        for q in splits.load(name):
            assert set(q) == set(data.PUBLIC_FIELDS)


def test_splits_disjoint_and_reproducible():
    made = splits.make()
    final = {q["question_id"] for q in made["final"]}
    assert not final & {q["question_id"] for q in made["pilot"]}
    assert [q["question_id"] for q in splits.load("final")] == sorted(final)
    assert len(final) == 125 and len({q["db_id"] for q in made["final"]}) == 11


@pytest.mark.parametrize("arm", ["C0", "C1", "C2", "C2m", "C3", "C3m", "C4", "C4m", "C3n", "C3v", "C4n", "C4v", "C4c", "C4p", "C4l", "C4x", "C4z", "C4w", "C4s"])
def test_no_gold_sql_in_prompts(arm):
    for q in splits.load("pilot") + splits.load("final") + splits.load("final2") + splits.load("final3") + splits.load("final4") + splits.load("final5"):
        for ev in (None, q["evidence"]):
            text = _norm(prompt.SYSTEM + prompt.user(q["db_id"], context.build(arm, q["db_id"], question=q["question"]), q["question"], ev))
            assert _norm(data.gold_sql(q["question_id"])) not in text


def test_context_is_deterministic_and_matched_arm_fits_budget():
    for db in data.databases():
        assert context.build("C2", db) == context.build("C2", db)
        assert len(context.build("C2m", db)) <= len(context.build("C1", db)) + 40


# --- evaluator parity with BIRD's official script -------------------------------------------------------------------

def _official():
    spec = importlib.util.spec_from_file_location("bird_eval", config.ROOT / "third_party/bird/evaluation.py")
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod


def test_ex_matches_official_evaluator():
    official = _official()
    for q in splits.load("pilot"):
        qid, db = q["question_id"], q["db_id"]
        gold = data.gold_sql(qid)
        for pred in (gold, 'SELECT COUNT(*) FROM sqlite_master', gold.rstrip("; ") + " LIMIT 1"):
            try:
                want = official.execute_sql(pred, gold, str(data.db_path(db)))
            except sqlite3.Error:
                want = 0
            assert evaluate.score(qid, db, pred)["ex"] == want, (qid, pred)


def test_outcomes():
    q = splits.load("smoke")[0]
    assert evaluate.score(q["question_id"], q["db_id"], "SELEC 1")["outcome"] == "syntax_error"
    assert evaluate.score(q["question_id"], q["db_id"], "select * from no_such_table")["outcome"] == "execution_error"
    assert evaluate.score(q["question_id"], q["db_id"], "")["outcome"] == "no_sql"


def test_read_only_execution():
    q = splits.load("smoke")[0]
    assert evaluate.score(q["question_id"], q["db_id"], "create table x(a)")["outcome"] == "execution_error"


# --- parsing ----------------------------------------------------------------------------------------------------------

@pytest.mark.parametrize("text,note", [
    ('{"sql": "SELECT 1", "answer_basis": "b"}', "json"),
    ('```json\n{"sql": "SELECT 1", "answer_basis": "b"}\n```', "json"),
    ('Here you go: {"sql": "SELECT 1", "answer_basis": "b"} done', "json_embedded"),
    ("```sql\nSELECT 1\n```", "bare_sql"),
    ("no idea", "unparseable"),
])
def test_parse(text, note):
    sql, _, got = prompt.parse(text)
    assert got == note
    if note != "unparseable":
        assert sql.upper().startswith("SELECT 1")


# --- spend cap, resume, scoring path ------------------------------------------------------------------------------------

def test_ledger_refuses_paid_without_cap(tmp_path):
    lg = ledger.Ledger(tmp_path / "l.json", None)
    assert lg.reserve(1.0, paid=False) == 0.0
    with pytest.raises(ledger.BudgetExceeded):
        lg.reserve(0.001)


def test_ledger_cap(tmp_path):
    lg = ledger.Ledger(tmp_path / "l.json", 1.0)
    h = lg.reserve(0.6)
    lg.settle(h, 0.5)
    with pytest.raises(ledger.BudgetExceeded):
        lg.reserve(0.6)
    assert ledger.Ledger(tmp_path / "l.json", 1.0).spent == 0.5  # persisted for resume


class _Oracle(providers.MockProvider):
    """Test-only: answers with the gold SQL to prove the scoring path reaches 100%."""
    def complete(self, system, user, **kw):
        qtext = user.split("## Question\n", 1)[1].split("\n\n", 1)[0]
        q = next(q for q in splits.load("smoke") if q["question"] == qtext)
        return providers.Completion(text=json.dumps({"sql": data.gold_sql(q["question_id"]), "answer_basis": "oracle"}))


def test_run_resume_and_oracle(tmp_path, monkeypatch):
    monkeypatch.setattr(config, "RUNS", tmp_path)
    monkeypatch.setattr(providers, "get", lambda m: _Oracle(m))
    m = runner.run("t", "smoke", ["C0"], ["mock"])
    assert m["records_written"] == 11
    recs = [json.loads(l) for l in (tmp_path / "t/records.jsonl").read_text().splitlines()]
    assert all(r["ex"] == 1 for r in recs)
    assert runner.run("t", "smoke", ["C0"], ["mock"])["records_written"] == 0  # resume: nothing redone


def test_scrub_detects_without_printing(tmp_path):
    (tmp_path / "a.json").write_text('{"k": "sk-ant-' + "x" * 30 + '"}')
    (tmp_path / "b.md").write_text("clean")
    hits = scrub.scan(tmp_path)
    assert {f for f, _ in hits} == {str(tmp_path / "a.json")}
    assert "anthropic_key" in {r for _, r in hits}


def test_measure_filter_keeps_matched_and_business():
    yaml = """  - table_name: loan
    measures:
      - id: problem_loan_rate
        expr: "x"
        synonyms: [default rate, delinquency rate]
      - id: total_amount
        expr: "y"
        synonyms: [principal sum]
      - id: board_kpi
        expr: "z"
        business_metric: true
    joins:
      - target_table: account"""
    out = context.filter_measures(yaml, "What is the default rate by region?")
    assert "problem_loan_rate" in out and "board_kpi" in out and "total_amount" not in out and "joins:" in out

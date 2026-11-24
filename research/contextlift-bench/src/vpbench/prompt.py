"""The neutral SQL prompt: public, identical for every model and arm. Only the context block changes."""
import json
import re

PROMPT_VERSION = "sql-v1"

SYSTEM = (
    "You are a text-to-SQL system. Given a SQLite database description and a question, write one SQLite query that "
    "answers the question. Return only a JSON object with two string fields: \"sql\" (the query) and "
    "\"answer_basis\" (one sentence on which tables, columns and filters the query relies on). No markdown."
)

OUTPUT_SCHEMA = {
    "type": "object",
    "properties": {"sql": {"type": "string"}, "answer_basis": {"type": "string"}},
    "required": ["sql", "answer_basis"],
    "additionalProperties": False,
}


def user(db_id, context, question, evidence=None):
    parts = [f"# Database: {db_id}", context, f"## Question\n{question}"]
    if evidence is not None:
        parts.append(f"## Evidence\n{evidence or '(none)'}")
    parts.append('Respond with JSON only: {"sql": "...", "answer_basis": "..."}')
    return "\n\n".join(parts)


_FENCE = re.compile(r"```(?:json|sql)?\s*(.*?)```", re.S | re.I)


def parse(text):
    """Returns (sql, answer_basis, parse_note). Accepts strict JSON, fenced JSON, or a bare SQL fallback (noted)."""
    if not text:
        return None, None, "empty"
    candidates = [text.strip()] + [m.strip() for m in _FENCE.findall(text)]
    for c in candidates:
        try:
            obj = json.loads(c)
            if isinstance(obj, dict) and isinstance(obj.get("sql"), str):
                return obj["sql"].strip(), obj.get("answer_basis"), "json"
        except json.JSONDecodeError:
            pass
    m = re.search(r"\{.*\}", text, re.S)
    if m:
        try:
            obj = json.loads(m.group(0))
            if isinstance(obj, dict) and isinstance(obj.get("sql"), str):
                return obj["sql"].strip(), obj.get("answer_basis"), "json_embedded"
        except json.JSONDecodeError:
            pass
    m = re.search(r"\b(with|select)\b.*", text, re.S | re.I)
    if m:
        return m.group(0).strip().rstrip("`").strip(), None, "bare_sql"
    return None, None, "unparseable"

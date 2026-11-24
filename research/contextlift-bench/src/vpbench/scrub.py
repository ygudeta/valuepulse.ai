"""Secret scan that must pass before anything is published. Reports file and rule name only, never the value."""
import re
from pathlib import Path

PATTERNS = {
    "anthropic_key": re.compile(r"sk-ant-[A-Za-z0-9_\-]{20,}"),
    "openai_key": re.compile(r"sk-(?:proj-|svcacct-)?[A-Za-z0-9_\-]{32,}"),
    "cursor_key": re.compile(r"\b(?:key|crsr)_[A-Za-z0-9]{32,}"),
    "bearer": re.compile(r"Bearer\s+[A-Za-z0-9._\-]{20,}"),
    "private_key": re.compile(r"-----BEGIN [A-Z ]*PRIVATE KEY-----"),
    "password_assign": re.compile(r"(?i)\b(?:password|passwd|pwd)\s*[=:]\s*['\"][^'\"\s]{6,}['\"]"),
    "home_path": re.compile(r"/Users/[A-Za-z0-9._\-]+/"),
}
TEXT = {".py", ".md", ".json", ".jsonl", ".txt", ".csv", ".toml", ".yaml", ".yml", ".html", ".sql", ".sh"}


def _env_values(env_files):
    vals = set()
    for f in env_files:
        for line in Path(f).read_text().splitlines():
            m = re.match(r"\s*(?:export\s+)?[A-Z0-9_]+\s*=\s*['\"]?([^'\"\s#]+)", line)
            if m and len(m.group(1)) >= 12:
                vals.add(m.group(1))
    return vals


def scan(root, env_files=(), skip=(".venv", ".git", "__pycache__", "third_party")):
    secrets = _env_values(env_files)
    hits = []
    for p in Path(root).rglob("*"):
        if not p.is_file() or p.suffix not in TEXT or any(s in p.parts for s in skip):
            continue
        text = p.read_text(errors="replace")
        for name, rx in PATTERNS.items():
            if rx.search(text):
                hits.append((str(p), name))
        if any(v in text for v in secrets):
            hits.append((str(p), "env_value"))
    return hits

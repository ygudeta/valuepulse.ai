#!/usr/bin/env python3
"""Personal-data and secrets scan for seed files: emails, people, hosts, credentials, tokens, conversations.

  python3 seed/tools/scan.py [files…]        (default: seed/products/*.json; exit 1 when anything is found)

Extra names to refuse (e.g. the people of the environment you exported from): VP_SCAN_DENY="Ada Lovelace,Grace Hopper".
"""
import glob
import json
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
EMAIL = re.compile(r"[A-Za-z0-9._%+-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+")
IPV4 = re.compile(r"\b(?:\d{1,3}\.){3}\d{1,3}\b")
SECRET = re.compile(r"(eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}|vps_[A-Za-z0-9_-]{8,}|vpc_[a-f0-9]{8,}|sk-ant-[A-Za-z0-9-]{8,}|sk-[A-Za-z0-9]{20,}|AKIA[0-9A-Z]{16}|-----BEGIN [A-Z ]*PRIVATE KEY)")
HOSTISH = re.compile(r"\b(localhost|host\.docker\.internal|[a-z0-9-]+\.(?:internal|local|lan|corp))\b", re.I)
# keys that would hold credentials, people or conversations; their presence (with a value) is a finding
BAD_KEYS = {"password", "secret", "token", "accesstoken", "refreshtoken", "apikey", "privatekey", "credentials", "host", "hostname",
            "email", "custodians", "favoritedby", "viewedby", "grants", "thread", "threads", "messages", "conversation", "recipients", "subscribers"}
ALLOWED_EMAIL = re.compile(r"@(example\.(com|org|net)|[a-z0-9-]+\.example)$", re.I)
# BIRD itself is public sample data; these placeholders are what the seed uses for people
PLACEHOLDERS = {"admin"}


def deny_names():
    names = [n.strip() for n in os.environ.get("VP_SCAN_DENY", "").split(",") if n.strip()]
    return [re.compile(r"\b" + re.escape(n) + r"\b", re.I) for n in names]


def walk(node, path, out, deny):
    if isinstance(node, dict):
        for k, v in node.items():
            p = f"{path}.{k}"
            if k.lower() in BAD_KEYS and v not in (None, "", [], {}, False) and v not in PLACEHOLDERS:
                out.append((p, f"key '{k}' has a value"))
            walk(v, p, out, deny)
    elif isinstance(node, list):
        for i, v in enumerate(node):
            walk(v, f"{path}[{i}]", out, deny)
    elif isinstance(node, str):
        for m in EMAIL.finditer(node):
            if not ALLOWED_EMAIL.search(m.group(0)):
                out.append((path, f"email {m.group(0)}"))
        for m in IPV4.finditer(node):
            if not m.group(0).startswith("0."):
                out.append((path, f"IP address {m.group(0)}"))
        for m in SECRET.finditer(node):
            out.append((path, f"credential-like text {m.group(0)[:12]}…"))
        for m in HOSTISH.finditer(node):
            out.append((path, f"host name {m.group(0)}"))
        for rx in deny:
            if rx.search(node):
                out.append((path, f"denied name {rx.pattern}"))


def scan_file(path):
    out = []
    walk(json.load(open(path)), "$", out, deny_names())
    return out


def main(files):
    files = files or sorted(glob.glob(os.path.join(HERE, "..", "products", "*.json")))
    total = 0
    for f in files:
        if os.path.basename(f) == "manifest.json":
            continue
        found = scan_file(f)
        total += len(found)
        print(f"{os.path.relpath(f)}: {'clean' if not found else f'{len(found)} finding(s)'}")
        for p, why in found[:50]:
            print(f"   {why}   at {p}")
    return 1 if total else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))

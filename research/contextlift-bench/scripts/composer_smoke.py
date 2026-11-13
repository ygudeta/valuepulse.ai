"""Smoke test: Cursor Composer through the official Cursor SDK, tools disabled, in an empty sandbox folder.

    pip install cursor-sdk          # tested with 1.3.1
    CURSOR_API_KEY=... python3 scripts/composer_smoke.py

Nov 13, 2026 result: status finished, 3.0 s wall (SDK 1,984 ms), correct SQL,
usage input 3,441 / output 85 / cache read 384 tokens for a ~70-token prompt.
"""
import os
import tempfile
import time

from cursor_sdk import Agent, AgentOptions, Cursor, LocalAgentOptions

print("models:", [getattr(m, "id", m) for m in Cursor.models.list()])

schema = "CREATE TABLE drivers (driverId INTEGER PRIMARY KEY, forename TEXT, surname TEXT, nationality TEXT);"
question = "How many drivers are British?"
sandbox = tempfile.mkdtemp(prefix="composer-sandbox-")  # the agent's cwd: empty, so it can't read or change any repo

start = time.monotonic()
result = Agent.prompt(
    "Return ONLY SQL (SQLite), no tools, no markdown.\n\n" + schema + "\n\nQuestion: " + question,
    AgentOptions(
        api_key=os.environ["CURSOR_API_KEY"],
        model="composer-2.5",
        tools=[],  # no tools
        local=LocalAgentOptions(cwd=sandbox),
    ),
)
print("status:", result.status, "| wall s:", round(time.monotonic() - start, 1), "| sdk ms:", result.duration_ms)
print("sql:", result.result)
print("usage:", result.usage)
print("sandbox still empty:", os.listdir(sandbox) == [])

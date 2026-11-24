"""Paths, models, prices and run settings. Every value here is recorded in each run's manifest."""
import os
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]  # research/contextlift-bench
BIRD_ROOT = Path(os.environ.get("CLB_BIRD_ROOT", Path.home() / "local-databases/bird"))
DEV_DIR = BIRD_ROOT / "dev/dev_20240627"
DEV_JSON = DEV_DIR / "dev.json"
DB_DIR = BIRD_ROOT / "dev/dev_databases/dev_databases"
SPLITS = ROOT / "splits"
CONTEXTS = ROOT / "contexts"
RUNS = ROOT / "runs"

DEV_JSON_SHA256_PREFIX = "630272f2b1c44d8c"  # pinned BIRD dev_20240627 (see docs/inventory.md)
SEED = 20261113

# USD per 1M tokens (input, output, cached input). Re-verify on the official pages before any paid run; the run
# manifest records these values and the date they were read.
PRICES_READ = "2026-11-13"
MODELS = {
    "mock": {"provider": "mock", "price": (0.0, 0.0, 0.0)},
    "claude-haiku-5-5": {"provider": "anthropic", "price": (0.10, 0.50, 0.01)},
    "gpt-6-luna": {"provider": "openai", "price": (0.10, 0.50, 0.01)},
    "gpt-5-nano": {"provider": "openai", "price": (0.05, 0.40, 0.005)},
    # larger tier (owner, Nov 14): price-matched pair at $2 / $10; Sonnet 5.5 is ValuePulse's production SQL model
    "claude-sonnet-5-5": {"provider": "anthropic", "price": (2.00, 10.00, 0.20)},
    "gpt-6.1-sol": {"provider": "openai", "price": (2.00, 10.00, 0.10)},
    # Cursor bills per run and reports charged cents; this price is only for budget reservations.
    "composer-2.5": {"provider": "cursor", "price": (0.50, 2.50, 0.05), "params": {"fast": "false"}},
}

ARMS = ("C0", "C1", "C2", "C3", "C4")
SQL_MAX_TOKENS = 2048
SQL_EFFORT = "low"
CALL_TIMEOUT_S = 120
MAX_RETRIES = 2  # transport errors only
SQL_TIMEOUT_S = 30.0  # same as BIRD's official evaluator
MAX_RESULT_ROWS = 1_000_000
CONCURRENCY = 2

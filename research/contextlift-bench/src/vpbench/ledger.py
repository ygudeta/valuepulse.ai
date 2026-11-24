"""Spend cap enforced in code: reserve an upper bound before every paid call, settle the actual cost after.

A paid call is refused when no cap is set or when spent + open reservations + this reservation would exceed it.
The ledger is persisted in the run folder so a resumed run continues from the same total.
"""
import json
import threading


class BudgetExceeded(Exception):
    pass


class Ledger:
    def __init__(self, path, cap_usd):
        self.path, self.cap = path, cap_usd
        self.lock = threading.Lock()
        state = json.loads(path.read_text()) if path.exists() else {}
        self.spent = state.get("spent_usd", 0.0)
        self.calls = state.get("calls", 0)
        self.reserved = 0.0

    def reserve(self, amount, paid=True):
        if not paid:
            return 0.0
        with self.lock:
            if self.cap is None:
                raise BudgetExceeded("paid call refused: no spend cap set (use --cap)")
            if self.spent + self.reserved + amount > self.cap:
                raise BudgetExceeded(f"spend cap ${self.cap:.2f} reached (spent ${self.spent:.4f}, reserved ${self.reserved:.4f})")
            self.reserved += amount
            return amount

    def settle(self, reserved, actual):
        with self.lock:
            self.reserved -= reserved
            self.spent += actual
            self.calls += 1
            self.path.write_text(json.dumps({"cap_usd": self.cap, "spent_usd": round(self.spent, 6), "calls": self.calls}))

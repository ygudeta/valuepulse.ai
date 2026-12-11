"""Composer bridge: an OpenAI-compatible endpoint on 127.0.0.1 that forwards to Cursor Composer via the Cursor SDK.

ValuePulse calls OpenAI-compatible providers with plain chat messages (text in, text out, no tool calling), so the
research and PulseBI agents can run on Composer by registering this endpoint as a local provider:

    vpbench bridge --port 8765 --cap 5.00      # endpoint http://127.0.0.1:8765/v1, model composer-2.5

Every call: tools disabled, an empty throwaway sandbox folder, fast mode off (config), spend cap enforced before
sending (HTTP 402 when refused), and one JSONL line with tokens, latency and cost in runs/bridge/<log>.jsonl.
`max_tokens` and `temperature` from the caller are logged but cannot be applied (the SDK has no such settings).
"""
import json
import threading
import time
import uuid
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

from . import config, providers
from .ledger import BudgetExceeded, Ledger

MODEL = "composer-2.5"


def _flatten(messages):
    """Chat messages -> one prompt. System text first, then turns labelled by role (ValuePulse sends one user turn)."""
    parts = []
    for m in messages or []:
        content = m.get("content")
        if isinstance(content, list):
            content = "\n".join(p.get("text", "") for p in content if isinstance(p, dict))
        parts.append(content if m.get("role") in ("user", None) and len(messages) == 1 else f"[{m.get('role')}]\n{content}")
    return "\n\n".join(parts)


def make_handler(provider, ledger, log_path, lock):
    class Handler(BaseHTTPRequestHandler):
        def log_message(self, *a):  # keep stdout quiet; calls go to the JSONL log
            pass

        def _send(self, code, body):
            data = json.dumps(body).encode()
            self.send_response(code)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(data)

        def do_GET(self):
            if self.path.rstrip("/") in ("/v1/models", "/models"):
                return self._send(200, {"object": "list", "data": [{"id": MODEL, "object": "model", "owned_by": "cursor"}]})
            self._send(404, {"error": {"message": "not found"}})

        def do_POST(self):
            if self.path.rstrip("/") not in ("/v1/chat/completions", "/chat/completions"):
                return self._send(404, {"error": {"message": "not found"}})
            req = json.loads(self.rfile.read(int(self.headers.get("Content-Length", 0))) or b"{}")
            if req.get("stream"):
                return self._send(400, {"error": {"message": "streaming not supported by the bridge"}})
            text_in = _flatten(req.get("messages"))
            entry = {"at": time.time(), "model": MODEL, "prompt_chars": len(text_in),
                     "ignored": {k: req.get(k) for k in ("max_tokens", "temperature", "top_p", "seed") if req.get(k) is not None}}
            try:
                held = ledger.reserve(provider.reserve(len(text_in), 16_000), provider.paid)
            except BudgetExceeded as e:
                entry.update(outcome="refused_budget")
                self._log(entry)
                return self._send(402, {"error": {"message": str(e), "type": "budget"}})
            try:
                c = provider.complete("", text_in)
            except Exception as e:
                ledger.settle(held, 0.0)
                entry.update(outcome="error", error=f"{type(e).__name__}"[:200])
                self._log(entry)
                return self._send(502, {"error": {"message": f"composer call failed: {type(e).__name__}"}})
            cost = provider.cost(c)
            ledger.settle(held, cost)
            entry.update(outcome="ok", input_tokens=c.input_tokens, cached_input_tokens=c.cached_input_tokens,
                         output_tokens=c.output_tokens, latency_ms=c.latency_ms, cost_usd=round(cost, 6), meta=c.meta)
            self._log(entry)
            self._send(200, {
                "id": "chatcmpl-" + uuid.uuid4().hex, "object": "chat.completion", "created": int(time.time()), "model": MODEL,
                "choices": [{"index": 0, "message": {"role": "assistant", "content": c.text}, "finish_reason": "stop"}],
                "usage": {"prompt_tokens": c.input_tokens, "completion_tokens": c.output_tokens,
                          "total_tokens": c.input_tokens + c.output_tokens,
                          "prompt_tokens_details": {"cached_tokens": c.cached_input_tokens}},
            })

        def _log(self, entry):
            with lock, open(log_path, "a") as f:
                f.write(json.dumps(entry, default=str) + "\n")

    return Handler


def serve(port=8765, cap_usd=None, log_name="bridge", provider=None, ready=None):
    out = config.RUNS / "bridge"
    out.mkdir(parents=True, exist_ok=True)
    provider = provider or providers.get(MODEL)
    ledger = Ledger(out / f"{log_name}-ledger.json", cap_usd)
    server = ThreadingHTTPServer(("127.0.0.1", port), make_handler(provider, ledger, out / f"{log_name}.jsonl", threading.Lock()))
    if ready:
        ready(server)
    try:
        server.serve_forever()
    finally:
        server.server_close()

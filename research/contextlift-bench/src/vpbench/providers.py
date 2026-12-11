"""Model adapters with one interface: complete(system, user) -> Completion.

Settings are identical across models where the API allows (max output tokens, reasoning effort, JSON output contract,
timeout, transport-only retries). What a provider cannot match is listed in `unmatched` and written to every record.
Keys come from the environment only and are never logged.
"""
import json
import os
import re
import tempfile
import time
from dataclasses import dataclass, field

from . import config, prompt


@dataclass
class Completion:
    text: str
    input_tokens: int = 0
    cached_input_tokens: int = 0
    output_tokens: int = 0
    reasoning_tokens: int | None = None
    latency_ms: int = 0
    ttft_ms: int | None = None
    provider_cost_usd: float | None = None  # when the provider reports what it charged
    meta: dict = field(default_factory=dict)


class TransientError(Exception):
    """Transport/availability failure that may be retried (counted and billed as an attempt)."""


class Provider:
    name = "base"
    paid = True
    unmatched: tuple = ()

    def __init__(self, model):
        self.model = model
        self.price = config.MODELS[model]["price"]

    def cost(self, c: Completion):
        if c.provider_cost_usd is not None:
            return c.provider_cost_usd
        pi, po, pc = self.price
        return ((c.input_tokens - c.cached_input_tokens) * pi + c.cached_input_tokens * pc + c.output_tokens * po) / 1e6

    def reserve(self, prompt_chars, max_tokens):
        """Upper-bound cost for a call, used by the ledger before sending (4 chars/token is generous for input)."""
        pi, po, _ = self.price
        overhead = 3_500 if self.name == "cursor" else 0
        return ((prompt_chars / 3 + overhead) * pi + max_tokens * po) / 1e6

    def settings(self):
        return {"max_tokens": config.SQL_MAX_TOKENS, "effort": config.SQL_EFFORT, "timeout_s": config.CALL_TIMEOUT_S,
                "unmatched": list(self.unmatched)}


class MockProvider(Provider):
    """Offline stand-in: no network, no key, no cost. Writes a naive COUNT(*) over the first table named in the question."""
    name, paid = "mock", False

    def complete(self, system, user, max_tokens=config.SQL_MAX_TOKENS, effort=config.SQL_EFFORT, schema=None):
        start = time.monotonic()
        tables = re.findall(r'CREATE TABLE\s+[`"\[]?(\w+)', user, re.I)
        q = user.split("## Question", 1)[-1].lower()
        table = next((t for t in tables if t.lower() in q), tables[0] if tables else "sqlite_master")
        text = json.dumps({"sql": f'SELECT COUNT(*) FROM "{table}"', "answer_basis": "mock"})
        return Completion(text=text, input_tokens=(len(system) + len(user)) // 4, output_tokens=len(text) // 4,
                          latency_ms=round((time.monotonic() - start) * 1000), meta={"mock": True})


class AnthropicProvider(Provider):
    name = "anthropic"
    unmatched = ("temperature: provider default (Haiku 5.5 rejects sampling settings)",)

    def __init__(self, model):
        super().__init__(model)
        import anthropic
        self._sdk = anthropic
        self.client = anthropic.Anthropic(api_key=os.environ["ANTHROPIC_API_KEY"], timeout=config.CALL_TIMEOUT_S, max_retries=0)

    def complete(self, system, user, max_tokens=config.SQL_MAX_TOKENS, effort=config.SQL_EFFORT, schema=None):
        a = self._sdk
        start, ttft = time.monotonic(), None
        try:
            with self.client.messages.stream(
                model=self.model, max_tokens=max_tokens, system=system,
                messages=[{"role": "user", "content": user}],
                output_config={"effort": effort, "format": {"type": "json_schema", "schema": schema or prompt.OUTPUT_SCHEMA}},
            ) as stream:
                for event in stream:
                    if ttft is None and event.type == "content_block_delta":
                        ttft = round((time.monotonic() - start) * 1000)
                msg = stream.get_final_message()
        except (a.APIConnectionError, a.APITimeoutError, a.RateLimitError, a.InternalServerError) as e:
            raise TransientError(f"{type(e).__name__}") from e
        text = next((b.text for b in msg.content if b.type == "text"), "")
        u = msg.usage
        cached = getattr(u, "cache_read_input_tokens", 0) or 0
        return Completion(text=text, input_tokens=u.input_tokens + cached, cached_input_tokens=cached,
                          output_tokens=u.output_tokens, latency_ms=round((time.monotonic() - start) * 1000), ttft_ms=ttft,
                          meta={"stop_reason": msg.stop_reason, "model": msg.model, "id": msg.id})


class OpenAIProvider(Provider):
    name = "openai"
    unmatched = ("temperature: fixed by OpenAI for reasoning models",)

    def __init__(self, model):
        super().__init__(model)
        import openai
        self._sdk = openai
        self.client = openai.OpenAI(api_key=os.environ["OPENAI_API_KEY"], timeout=config.CALL_TIMEOUT_S, max_retries=0)

    def complete(self, system, user, max_tokens=config.SQL_MAX_TOKENS, effort=config.SQL_EFFORT, schema=None):
        o = self._sdk
        start, ttft, parts, usage, meta = time.monotonic(), None, [], None, {}
        try:
            stream = self.client.chat.completions.create(
                model=self.model, max_completion_tokens=max_tokens, reasoning_effort=effort,
                messages=[{"role": "system", "content": system}, {"role": "user", "content": user}],
                response_format={"type": "json_schema", "json_schema": {"name": "answer", "schema": schema or prompt.OUTPUT_SCHEMA, "strict": True}},
                stream=True, stream_options={"include_usage": True},
            )
            for chunk in stream:
                if chunk.usage:
                    usage = chunk.usage
                meta["model"], meta["id"] = chunk.model, chunk.id
                for ch in chunk.choices:
                    if ch.delta and ch.delta.content:
                        if ttft is None:
                            ttft = round((time.monotonic() - start) * 1000)
                        parts.append(ch.delta.content)
                    if ch.finish_reason:
                        meta["stop_reason"] = ch.finish_reason
        except (o.APIConnectionError, o.APITimeoutError, o.RateLimitError, o.InternalServerError) as e:
            raise TransientError(f"{type(e).__name__}") from e
        pd = getattr(usage, "prompt_tokens_details", None)
        cd = getattr(usage, "completion_tokens_details", None)
        return Completion(text="".join(parts), input_tokens=usage.prompt_tokens if usage else 0,
                          cached_input_tokens=(getattr(pd, "cached_tokens", 0) or 0) if pd else 0,
                          output_tokens=usage.completion_tokens if usage else 0,
                          reasoning_tokens=getattr(cd, "reasoning_tokens", None) if cd else None,
                          latency_ms=round((time.monotonic() - start) * 1000), ttft_ms=ttft, meta=meta)


class CursorProvider(Provider):
    """Composer through the official Cursor SDK: no tools, an empty throwaway sandbox folder, fast mode off."""
    name = "cursor"
    unmatched = ("max output tokens: not settable", "reasoning effort: not settable", "temperature: not settable",
                 "JSON output: prompt-enforced, validated after", "~3.4K tokens of Cursor's own instructions per call")

    def __init__(self, model):
        super().__init__(model)
        import cursor_sdk
        self._sdk = cursor_sdk
        self.key = os.environ["CURSOR_API_KEY"]
        self.params = config.MODELS[model].get("params", {})

    def complete(self, system, user, max_tokens=None, effort=None, schema=None):
        c = self._sdk
        sandbox = tempfile.mkdtemp(prefix="clb-composer-")
        start = time.monotonic()
        try:
            res = c.Agent.prompt(
                system + "\n\n" + user,
                c.AgentOptions(
                    api_key=self.key, tools=[],
                    model=c.ModelSelection(id=self.model, params=[c.ModelParameterValue(id=k, value=v) for k, v in self.params.items()]),
                    local=c.LocalAgentOptions(cwd=sandbox),
                ),
            )
        except (c.NetworkError, c.APITimeoutError, c.RateLimitError, c.InternalServerError) as e:
            raise TransientError(f"{type(e).__name__}") from e
        finally:
            leftover = os.listdir(sandbox)
            try:
                os.rmdir(sandbox)
            except OSError:
                pass
        u = res.usage
        return Completion(text=res.result or "", input_tokens=getattr(u, "input_tokens", 0) or 0,
                          cached_input_tokens=getattr(u, "cache_read_tokens", 0) or 0,
                          output_tokens=getattr(u, "output_tokens", 0) or 0,
                          reasoning_tokens=getattr(u, "reasoning_tokens", None),
                          latency_ms=round((time.monotonic() - start) * 1000),
                          meta={"status": str(res.status), "sdk_ms": res.duration_ms, "run_id": res.id,
                                "error_code": res.error_code, "sandbox_untouched": leftover == [], "params": self.params})


def get(model):
    kind = config.MODELS[model]["provider"]
    return {"mock": MockProvider, "anthropic": AnthropicProvider, "openai": OpenAIProvider, "cursor": CursorProvider}[kind](model)

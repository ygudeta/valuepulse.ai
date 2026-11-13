import json
import threading
import urllib.error
import urllib.request

import pytest

from vpbench import bridge, config, providers


class _FakeComposer(providers.MockProvider):
    paid = True  # behave like a paid provider so the cap applies

    def __init__(self):
        super().__init__("composer-2.5")
        self.prompts = []

    def complete(self, system, user, **kw):
        self.prompts.append(user)
        return providers.Completion(text="hello from composer", input_tokens=4000, output_tokens=10, latency_ms=5)


@pytest.fixture
def server(tmp_path, monkeypatch):
    monkeypatch.setattr(config, "RUNS", tmp_path)
    fake, box = _FakeComposer(), {}
    ready = threading.Event()
    t = threading.Thread(target=bridge.serve, kwargs=dict(port=0, cap_usd=0.041, log_name="t", provider=fake,
                                                         ready=lambda s: (box.update(s=s), ready.set())), daemon=True)
    t.start()
    ready.wait(5)
    yield f"http://127.0.0.1:{box['s'].server_address[1]}", fake, tmp_path
    box["s"].shutdown()


def _post(url, body):
    req = urllib.request.Request(url + "/v1/chat/completions", json.dumps(body).encode(), {"Content-Type": "application/json"})
    with urllib.request.urlopen(req) as r:
        return json.loads(r.read())


def test_openai_shape_cap_and_log(server):
    url, fake, root = server
    models = json.loads(urllib.request.urlopen(url + "/v1/models").read())
    assert models["data"][0]["id"] == "composer-2.5"
    r = _post(url, {"model": "composer-2.5", "messages": [{"role": "user", "content": "hi"}], "max_tokens": 50})
    assert r["choices"][0]["message"]["content"] == "hello from composer"
    assert r["usage"]["prompt_tokens"] == 4000
    assert fake.prompts == ["hi"]
    # each call reserves ~$0.04 (16K output allowance); after ~$0.002 spent, a second reservation exceeds $0.041
    with pytest.raises(urllib.error.HTTPError) as e:
        _post(url, {"messages": [{"role": "user", "content": "again"}]})
    assert e.value.code == 402
    log = [json.loads(l) for l in (root / "bridge/t.jsonl").read_text().splitlines()]
    assert [l["outcome"] for l in log] == ["ok", "refused_budget"]
    assert log[0]["ignored"] == {"max_tokens": 50}

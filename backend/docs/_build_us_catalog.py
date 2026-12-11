"""One-off builder: generates ValuePulse.Backend/Data/ai-models-us-catalog.json from models.dev snapshot."""
import hashlib
import json
import os
import re

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SNAPSHOT = os.path.join(ROOT, "docs", "models-dev-api.json")
OUT = os.path.join(ROOT, "ValuePulse.Backend", "Data", "ai-models-us-catalog.json")
MODELS_DEV_URL = "https://models.dev/api.json"


def ensure_snapshot() -> None:
    if os.path.exists(SNAPSHOT) and os.path.getsize(SNAPSHOT) > 1_000_000:
        return
    print("Downloading models.dev snapshot...")
    import urllib.request

    os.makedirs(os.path.dirname(SNAPSHOT), exist_ok=True)
    request = urllib.request.Request(MODELS_DEV_URL, headers={"User-Agent": "ValuePulse-Backend/1.0"})
    with urllib.request.urlopen(request) as resp:
        data = resp.read()
    with open(SNAPSHOT, "wb") as f:
        f.write(data)


PROVIDERS = {
    "wfrdzzmkiy": ("openai", "OpenAI", "openai"),
    "bkx4e4x0gr": ("anthropic", "Anthropic", "anthropic"),
    "vzn4eixizl": ("amazon-bedrock", "Amazon Bedrock", "amazon-bedrock"),
    "6yv9ofkjoi": ("azure", "Azure", "azure"),
    "muutq96xuz": ("azure-cognitive-services", "Azure Cognitive Services", "azure"),
    "mo7syy6z8w": ("google-vertex", "Google Vertex", "google"),
    "zvxt7dckls": ("xai", "xAI", "xai"),
    "iv8mszjx6m": ("groq", "Groq", "groq"),
    "scmhi4p9k1": ("cerebras", "Cerebras", "cerebras"),
}


def catalog_id(provider_id: str, model_id: str) -> str:
    digest = hashlib.sha256(f"{provider_id}:{model_id}".encode()).hexdigest()
    return digest[:10]


def display_name(prefix: str, raw_name: str, model_id: str) -> str:
    name = raw_name or model_id
    if name.lower().startswith(prefix.lower()):
        return name
    return f"{prefix}: {name}"


def map_costs(cost: dict | None) -> dict:
    if not cost:
        return {"input": 0.0, "output": 0.0}
    result = {
        "input": cost.get("input", 0.0),
        "output": cost.get("output", 0.0),
    }
    reason = cost.get("reasoning")
    cache = cost.get("cache_read", cost.get("cache_write"))
    if reason is not None:
        result["reason"] = reason
    if cache is not None:
        result["cache"] = cache
    return result


DESCRIPTION_OVERRIDES = {
    "gpt-5.5-pro": (
        "High-capability model optimized for deep reasoning and accuracy on complex, "
        "high-stakes workloads. Features a 1M+ token context window."
    ),
    "gpt-5.5": (
        "Frontier model for complex professional workloads with stronger reasoning "
        "and improved token efficiency."
    ),
}


def resolve_description(model_id: str, name: str, existing: str | None) -> str:
    if existing:
        return existing
    if model_id in DESCRIPTION_OVERRIDES:
        return DESCRIPTION_OVERRIDES[model_id]
    return f"{name} available for chat and completion workloads."


def map_limits(limit: dict | None) -> dict:
    if not limit:
        return {"context": 0}
    result = {"context": limit.get("context", 0)}
    if limit.get("output") is not None:
        result["output"] = limit["output"]
    return result


def main() -> None:
    ensure_snapshot()
    with open(SNAPSHOT, encoding="utf-8") as f:
        snapshot = json.load(f)

    catalog: dict[str, list] = {}
    total = 0

    for provider_id, (md_key, prefix, image_key) in PROVIDERS.items():
        models_obj = snapshot.get(md_key, {}).get("models", {})
        image = f"/proto/images/models/{image_key}.svg"
        items = []

        for model_id in sorted(models_obj.keys()):
            m = models_obj[model_id]
            item = {
                "id": catalog_id(provider_id, model_id),
                "modelId": model_id,
                "name": display_name(prefix, m.get("name", model_id), model_id),
                "costs": map_costs(m.get("cost")),
                "limits": map_limits(m.get("limit")),
                "image": image,
            }
            desc = resolve_description(model_id, item["name"], m.get("description"))
            item["description"] = desc
            items.append(item)

        catalog[provider_id] = items
        total += len(items)

    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, "w", encoding="utf-8") as f:
        json.dump(
            {
                "version": 1,
                "source": "models.dev",
                "generatedAt": "2026-05-29",
                "providerCount": len(PROVIDERS),
                "modelCount": total,
                "providers": catalog,
            },
            f,
            indent=2,
        )
        f.write("\n")

    print(f"Wrote {OUT} ({total} models across {len(PROVIDERS)} providers)")


if __name__ == "__main__":
    main()

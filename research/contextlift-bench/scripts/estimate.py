"""ContextLift cost estimate: small models only, no stronger reference model.

Planning prices in USD per 1M tokens are NOT verified: re-check the official Anthropic and Azure OpenAI pricing pages
before any paid run. Azure OpenAI Global Standard is assumed to match OpenAI list prices.
"""
CORE = {  # model: (input $/1M, output $/1M)
    "claude-haiku-5-5": (0.10, 0.50),       # Anthropic API, prompts <= 100K tokens ($0.50/$2.50 above)
    "azure gpt-5.4-mini": (0.75, 4.50),     # Azure OpenAI, valuepulse.openai.azure.com, model version 2026-03-17
}
OPTIONAL = {"azure gpt-5.4-nano": (0.20, 1.25)}            # cheapest OpenAI tier, deployable on the same resource
EXPLORATORY = {"cursor composer-2.5": (0.50, 2.50)}         # no model API: Cursor-agent track only, not in totals

OUT = 600  # output tokens per SQL call, the same cap for every model (SQL + reasoning allowance)
CTX = {"C0": 1500, "C1": 3300, "C2": 8000, "C3": 38000, "C4": 38000}  # input tokens per SQL call (see COST_ESTIMATE.md)


def call(price, inp, out=OUT):
    i, o = price
    return (inp * i + out * o) / 1e6


def plan(models):
    """Cost per milestone for a set of models."""
    m = {}
    m["M2 pilot: 60 Q x C0,C1,C3 x 3 repeats, evidence-off"] = {
        k: sum(call(p, CTX[a]) for a in ("C0", "C1", "C3")) * 60 * 3 for k, p in models.items()}
    m["M3 core SQL: 500 frozen Q x C0-C4 x evidence on/off"] = {
        k: sum(call(p, CTX[a]) for a in CTX) * 500 * 2 for k, p in models.items()}
    m["M5a deep research: 25 cases x C1,C3 x 3 repeats (714K in / 25K out per case)"] = {
        k: call(p, 714_000, 25_000) * 25 * 2 * 3 for k, p in models.items()}
    m["M5b PulseBI: 15 specs x C1,C3 x 3 repeats (153K in / 20K out per build)"] = {
        k: call(p, 153_000, 20_000) * 15 * 2 * 3 for k, p in models.items()}
    return m


def report(title, models):
    print(f"\n=== {title} ===")
    total = 0.0
    for name, costs in plan(models).items():
        print(name)
        for k, v in costs.items():
            print(f"  {k:24} ${v:8.2f}")
        total += sum(costs.values())
    return total


print("per-call SQL cost (C0 / C1 / C3):")
for k, p in {**CORE, **OPTIONAL, **EXPLORATORY}.items():
    print(f"  {k:24} " + " / ".join(f"${call(p, CTX[a]):.4f}" for a in ("C0", "C1", "C3")))

core = report("CORE: Haiku 5.5 + Azure GPT-5.4 mini", CORE)
# research answers are judged once per answer by a small model, validated against a blinded human sample
judge = 25 * 2 * 3 * len(CORE) * call(CORE["claude-haiku-5-5"], 20_000, 1_500)
prep = 2.2  # ValuePulse enrichment of 11 BIRD DBs (~75 tables) + generic profiling baseline
core_total = core + judge + prep
print(f"\njudge ${judge:.2f}  context preparation ${prep:.2f}")
print(f"CORE TOTAL: ${core_total:.0f}   +25% contingency: ${core_total * 1.25:.0f}")

nano = report("OPTIONAL: + Azure GPT-5.4 nano", OPTIONAL)
nano_total = nano + 25 * 2 * 3 * call(CORE["claude-haiku-5-5"], 20_000, 1_500)
print(f"\nWITH NANO: ${core_total + nano_total:.0f}   +25%: ${(core_total + nano_total) * 1.25:.0f}")

ex = sum(call(p, CTX[a]) for p in EXPLORATORY.values() for a in ("C0", "C1", "C3")) * 60 * 3
print(f"\nEXPLORATORY (not in totals): Composer SQL pilot via Cursor agent, token-equivalent ~${ex:.2f}")

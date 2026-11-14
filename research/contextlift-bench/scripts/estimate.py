"""ContextLift cost estimate: small models only, no stronger reference model.

Prices in USD per 1M tokens, Standard tier. OpenAI prices read from developers.openai.com/api/docs/pricing on
Nov 13, 2026; Anthropic from its model notes; Composer from third-party pages (confirm in Cursor's docs). Re-check
before any paid run.
"""
CORE = {  # model: (input $/1M, output $/1M)
    "claude-haiku-5-5": (0.10, 0.50),       # Anthropic API, prompts <= 100K tokens ($0.50/$2.50 above)
    "openai gpt-6-luna": (0.10, 0.50),      # OpenAI API: same price as Haiku 5.5; cached input $0.01
}
CORE["cursor composer-2.5"] = (0.50, 2.50)  # Cursor SDK (cursor-sdk 1.3.1), tools disabled, empty sandbox cwd
OPTIONAL = {"openai gpt-5-nano": (0.05, 0.40)}             # cheapest OpenAI model, two generations older
EXPLORATORY = {}
# Cursor adds its own instructions to every call: measured 3,441 billed input tokens for a ~70-token prompt (Nov 13, 2026)
OVERHEAD_IN = {"cursor composer-2.5": 3_370}

OUT = 600  # output tokens per SQL call, the same cap for every model (SQL + reasoning allowance)
CTX = {"C0": 1000, "C1": 2650, "C2": 4250, "C3": 12800, "C4": 11150}  # all measured by vpbench (Nov 13): C3/C4 = exported ValuePulse context


def call(price, inp, out=OUT, extra=0):
    i, o = price
    return ((inp + extra) * i + out * o) / 1e6


# Owner, Nov 13, 2026: every tier cut by 75% (was pilot 60, core 500, research 25, PulseBI 15)
PILOT_Q, CORE_Q, RESEARCH_CASES, PULSEBI_SPECS = 15, 125, 6, 4


def plan(models):
    """Cost per milestone for a set of models."""
    m = {}
    m[f"M2 pilot: {PILOT_Q} Q x C0,C1,C3 x 3 repeats, evidence-off"] = {
        k: sum(call(p, CTX[a], extra=OVERHEAD_IN.get(k, 0)) for a in ("C0", "C1", "C3")) * PILOT_Q * 3 for k, p in models.items()}
    m[f"M3 core SQL: {CORE_Q} frozen Q x C0-C4 x evidence on/off"] = {
        k: sum(call(p, CTX[a], extra=OVERHEAD_IN.get(k, 0)) for a in CTX) * CORE_Q * 2 for k, p in models.items()}
    m[f"M5a deep research: {RESEARCH_CASES} cases x C1,C3 x 3 repeats (714K in / 25K out per case)"] = {
        k: call(p, 714_000, 25_000) * RESEARCH_CASES * 2 * 3 for k, p in models.items()}
    m[f"M5b PulseBI: {PULSEBI_SPECS} specs x C1,C3 x 3 repeats (153K in / 20K out per build)"] = {
        k: call(p, 153_000, 20_000) * PULSEBI_SPECS * 2 * 3 for k, p in models.items()}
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

core = report("CORE: Haiku 5.5 + GPT-6 Luna + Composer 2.5", CORE)
# research answers are judged once per answer by a small model, validated against a blinded human sample
judge = RESEARCH_CASES * 2 * 3 * len(CORE) * call(CORE["claude-haiku-5-5"], 20_000, 1_500)
prep = 2.2  # ValuePulse enrichment of 11 BIRD DBs (~75 tables) + generic profiling baseline
core_total = core + judge + prep
print(f"\njudge ${judge:.2f}  context preparation ${prep:.2f}")
print(f"CORE TOTAL: ${core_total:.0f}   +25% contingency: ${core_total * 1.25:.0f}")

nano = report("OPTIONAL: + GPT-5 nano (cheapest, older)", OPTIONAL)
nano_total = nano + RESEARCH_CASES * 2 * 3 * call(CORE["claude-haiku-5-5"], 20_000, 1_500)
print(f"\nWITH NANO: ${core_total + nano_total:.0f}   +25%: ${(core_total + nano_total) * 1.25:.0f}")



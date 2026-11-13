"""ContextLift cost estimate. Planning prices (USD per 1M tokens) are NOT verified; re-check before any paid run."""
PRICES = {  # model: (input, output)
    "haiku-5.5": (0.10, 0.50),        # Anthropic, prompts <=100K tokens
    "gpt-5.4-mini": (0.75, 4.50),     # OpenAI small (verify; newer tier may exist)
    "composer-2.5": (0.50, 2.50),     # Cursor, exploratory track only (no documented model API)
    "sonnet-5.5-ref": (2.00, 10.00),  # stronger reference
}
OUT = 600  # output tokens per SQL call (SQL + visible reasoning/thinking allowance)
CTX = {"C0": 1500, "C1": 3300, "C2": 8000, "C3": 38000, "C4": 38000}  # input tokens per SQL call
def call(m, inp, out=OUT): i, o = PRICES[m]; return (inp * i + out * o) / 1e6
def sql(models, arms, questions, repeats, evidence_modes=1):
    return {m: sum(call(m, CTX[a]) for a in arms) * questions * repeats * evidence_modes for m in models}
def agentic(models, cases, arms, repeats, inp, out):
    return {m: call(m, inp, out) * cases * arms * repeats for m in models}
def show(title, d):
    print(f"\n{title}"); [print(f"  {m:16} ${v:8.2f}") for m, v in d.items()]; print(f"  {'TOTAL':16} ${sum(d.values()):8.2f}"); return sum(d.values())
print("per-call SQL cost (C0 / C1 / C3):")
for m in PRICES: print(f"  {m:16} " + " / ".join(f"${call(m, CTX[a]):.4f}" for a in ("C0", "C1", "C3")))
core = ["haiku-5.5", "gpt-5.4-mini", "composer-2.5"]
t = {}
t["pilot"] = show("M2 pilot: 60 Q x 3 arms (C0,C1,C3) x 3 repeats, evidence-off (+Sonnet ref 1 repeat)",
    {**sql(core, ["C0","C1","C3"], 60, 3), **sql(["sonnet-5.5-ref"], ["C0","C1","C3"], 60, 1)})
t["core500"] = show("M3 core SQL: 500 frozen Q (simple+moderate+challenging) x 5 arms x evidence on/off x 1 (+ref C1,C3)",
    {**sql(core, list(CTX), 500, 1, 2), **sql(["sonnet-5.5-ref"], ["C1","C3"], 500, 1)})
t["corefull"] = show("M3 alt: full dev 1,534 Q, same design",
    {**sql(core, list(CTX), 1534, 1, 2), **sql(["sonnet-5.5-ref"], ["C1","C3"], 1534, 1)})
t["research"] = show("Deep research: 25 cases x 2 arms (C1,C3) x 3 repeats (ref 1 repeat); measured 714K in / 25K out per case",
    {**agentic(core, 25, 2, 3, 714_000, 25_000), **agentic(["sonnet-5.5-ref"], 25, 2, 1, 714_000, 25_000)})
judge = 25 * 2 * (3 * 3 + 1) * call("sonnet-5.5-ref", 20_000, 1_500); print(f"  research LLM-judge (Sonnet, 20K in / 1.5K out per answer): ${judge:.2f}")
t["pulsebi"] = show("PulseBI build: 15 specs x 2 arms x 3 repeats (ref 1); measured 153K in / 20K out per build",
    {**agentic(core, 15, 2, 3, 153_000, 20_000), **agentic(["sonnet-5.5-ref"], 15, 2, 1, 153_000, 20_000)})
prep = 1.2 + 1.0; print(f"\ncontext preparation (ValuePulse enrichment of 11 BIRD DBs ~75 tables + generic baseline): ~${prep:.2f}")
base = t["pilot"] + t["core500"] + t["research"] + judge + t["pulsebi"] + prep
print(f"\nPLAN TOTAL (500-Q core): ${base:.0f}  +25% contingency = ${base*1.25:.0f}")
print(f"PLAN TOTAL (full 1,534-Q core): ${base - t['core500'] + t['corefull']:.0f}  +25% = ${(base - t['core500'] + t['corefull'])*1.25:.0f}")

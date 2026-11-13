# ContextLift Bench

**Small models, rich context: what enterprise analytics really costs.**

ContextLift measures whether economical LLMs, given ValuePulse-generated context, can answer enterprise analytics
tasks as reliably as stronger models, and what that costs in money and time. It compares models on identical
tasks across four levels of work:

| Tier | Task | Source |
|---|---|---|
| T1 | Simple text-to-SQL | BIRD dev, `simple` label |
| T2 | Medium / hard text-to-SQL | BIRD dev, `moderate` + `challenging` labels |
| T3 | Deep research (multi-step, cited answer) | Custom cases on BIRD databases (not an official BIRD result) |
| T4 | PulseBI dashboard build | Custom specs on BIRD databases (not an official BIRD result) |

Models (exact IDs fixed only after live access and pricing checks):

| Role | Candidate | Status |
|---|---|---|
| Economical | Anthropic Claude Haiku 5.5 | Key available |
| Economical | OpenAI small model (GPT-5.4 mini / nano, or a newer tier) | **No OpenAI key configured yet** |
| Economical, exploratory | Cursor Composer 2.5 | **No documented model API**; separate system-level track only (see PLAN §3) |
| Reference | Anthropic Claude Sonnet 5.5 | Key available |

**Status: plan only. No experiments have been run and no results are claimed.**

- [PLAN.md](PLAN.md): design, milestones, metrics, risks
- [COST_ESTIMATE.md](COST_ESTIMATE.md): cost and time estimate, with every assumption
- [docs/inventory-preview.md](docs/inventory-preview.md): what is actually in `~/local-databases/bird`
- [docs/decisions.md](docs/decisions.md): open decisions that need an owner
- [docs/source-protocol.md](docs/source-protocol.md): the research protocol this plan implements (Nov 13, 2026)
- [scripts/estimate.py](scripts/estimate.py): reproduces every number in COST_ESTIMATE.md

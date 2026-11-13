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

Models: small models only, run with identical settings (no stronger reference model):

| Model | Access | Status |
|---|---|---|
| Claude Haiku 5.5 (`claude-haiku-5-5`) | Anthropic API | Ready |
| GPT-5.4 mini (`gpt-5.4-mini`, version 2026-03-17) | Azure OpenAI, `valuepulse.openai.azure.com` | **Deployment to create** |
| GPT-5.4 nano (optional) | Azure OpenAI | Optional |
| Cursor Composer 2.5 (`composer-2.5`) | Cursor SDK (`cursor-sdk`), tools disabled | Verified working (Nov 13) |

Estimated cost: **$373** for the core study (Haiku + GPT-5.4 mini + Composer), $466 with 25% contingency. See COST_ESTIMATE.md.

**Status: plan only. No experiments have been run and no results are claimed.**

- [PLAN.md](PLAN.md): design, milestones, metrics, risks
- [COST_ESTIMATE.md](COST_ESTIMATE.md): cost and time estimate, with every assumption
- [docs/inventory-preview.md](docs/inventory-preview.md): what is actually in `~/local-databases/bird`
- [docs/decisions.md](docs/decisions.md): open decisions that need an owner
- [docs/source-protocol.md](docs/source-protocol.md): the research protocol this plan implements (Nov 13, 2026)
- [scripts/estimate.py](scripts/estimate.py): reproduces every number in COST_ESTIMATE.md

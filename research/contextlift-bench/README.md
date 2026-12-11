# ContextLift Bench

**Small models, rich context: what enterprise analytics really costs.**

ContextLift measures whether economical LLMs, given ValuePulse-generated context, can answer enterprise analytics
tasks reliably, and what that costs in money and time. It compares models on identical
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
| GPT-6 Luna (`gpt-6-luna`) | OpenAI API | Verified working (Nov 13); same price as Haiku 5.5 |
| GPT-5 nano (optional) | OpenAI API | Optional, cheapest |
| Cursor Composer 2.5 (`composer-2.5`) | Cursor SDK (`cursor-sdk`), tools disabled | Verified working (Nov 13) |

Size (owner, Nov 13: every tier cut by 75%): 15 pilot + 125 core SQL questions, 6 deep-research questions, 4 PulseBI
board specs. Estimated cost: **$39** for the core study (Haiku 5.5 + GPT-6 Luna + Composer 2.5), $49 with 25%
contingency. See COST_ESTIMATE.md.

**Status (Nov 14, 2026): study complete.** Findings: [docs/REPORT.md](docs/REPORT.md); generated tables: [docs/RESULTS.md](docs/RESULTS.md). Publication waits on the BIRD licence question (decision 9).

Quick start (offline, no keys):

```bash
uv sync --all-extras
uv run vpbench inventory                    # M0 checksums -> docs/inventory.md
uv run vpbench splits                       # frozen smoke / pilot / final splits -> splits/
uv run vpbench run --run-id mock --split smoke --arms C0,C1,C2 --models mock --evidence off,on
uv run pytest                               # incl. parity with BIRD's official evaluator
```

Paid runs need a cap: `uv run vpbench run ... --models claude-haiku-5-5,gpt-6-luna,composer-2.5 --cap 3.00`.

- [PLAN.md](PLAN.md): design, milestones, metrics, risks
- [COST_ESTIMATE.md](COST_ESTIMATE.md): cost and time estimate, with every assumption
- [docs/inventory-preview.md](docs/inventory-preview.md): what is actually in `~/local-databases/bird`
- [docs/decisions.md](docs/decisions.md): open decisions that need an owner
- [docs/inventory.md](docs/inventory.md): M0 inventory with checksums
- [docs/tasks.md](docs/tasks.md): the 6 research questions and 4 PulseBI boards (frozen)
- [src/vpbench](src/vpbench): the harness (splits, contexts C0-C4, providers, evaluator, spend cap, Composer bridge)
- [docs/source-protocol.md](docs/source-protocol.md): the research protocol this plan implements (Nov 13, 2026)
- [scripts/estimate.py](scripts/estimate.py): reproduces every number in COST_ESTIMATE.md

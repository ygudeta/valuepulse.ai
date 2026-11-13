> Source research protocol supplied by the project owner on Nov 13, 2026, kept verbatim. ContextLift Bench implements it; see ../PLAN.md.

Small Models, Rich Context Evaluation

A reproducible study of quality, latency, and cost for enterprise analytics

Prepared for ValuePulse.ai • November 13, 2026

Status: research protocol and Claude Code implementation handoff. No experiments have been run and no results are claimed.

1. Goal and research contribution

Evaluate fast, economical LLMs on identical analytics tasks, then measure whether ValuePulse context improves their reliability enough to justify its preparation and runtime costs. Extend from SQL generation to widget selection, evidence-based research, and Power BI report creation.

Use BIRD, not BERT. BIRD is a database-grounded text-to-SQL benchmark; BERT is a model family. The user-provided local dataset root is ~/local-databases/bird/. This path was unavailable in the planning environment; Claude Code must inspect the user's actual copy. Do not assume a release, directory structure, question count, or database dialect from the path alone.

Proposed title: Small Models, Rich Context: Quality–Latency–Cost Trade-offs in Enterprise Analytics.

The contribution is a reproducible, paired comparison of model × context × task complexity, with public prompts, predictions, evaluation code, and cost accounting. Treat ValuePulse as a hypothesis to test, not a presumed winner. A useful negative result is still a valid result.

Research questions:





Under identical inputs, how do economical models differ in SQL execution accuracy, latency, and cost?



Does automatically generated ValuePulse context improve accuracy relative to schema-only, BIRD metadata, and a generic metadata-enrichment baseline?



Do improvements persist with matched context budgets, across databases, and across BIRD difficulty labels?



How much benefit remains when question-specific BIRD evidence is withheld?



Can economical models complete tool-driven widget and research tasks reliably?



At a specified quality target, which model/context configuration minimizes cost and meets a latency constraint?

2. Source grounding and what each source contributes

BIRD-SQL

Official project: https://bird-bench.github.io/

Use its downloadable development resources and official execution evaluator, pinned to a specific release and commit. Record source URLs, release date, checksums, licenses, and any local modifications. The project advertises CC BY-SA 4.0 for its data [owner note, Nov 13, 2026: the BIRD README at commit dec31ae says CC BY-NC 4.0, academic use only; see PLAN.md §9]; verify the exact downloaded artifacts and any database-specific terms before redistribution. Keep benchmark labels and split names exactly as distributed. Do not claim coverage of every BIRD domain if the chosen split contains only a subset.

Agentar-Scale-SQL: Advancing Text-to-SQL through Orchestrated Test-Time Scaling

User-supplied version: https://arxiv.org/html/2509.24403v6

This Ant Group and collaborating institutions paper combines internal reasoning, sequential refinement, and parallel candidate generation/selection. It motivates an optional later comparison between one-shot generation and bounded repair or candidate selection. These strategies consume different amounts of inference, so count every call. Do not compare its published leaderboard score directly with a local development-split score and imply a controlled result.

Automatic Metadata Extraction for Text-to-SQL

AT&T paper: https://arxiv.org/pdf/2505.19988

This is the closest conceptual reference for the ValuePulse context experiment. It investigates profiling, query-log analysis, and SQL-to-text metadata generation on BIRD. It distinguishes experiments with and without question-specific evidence and notes the practical scarcity of rich database documentation. Use it to motivate a generic metadata baseline, careful evidence separation, and end-to-end enrichment cost reporting.

Supporting references





HELM: https://arxiv.org/abs/2211.09110 — standardized, multi-metric evaluation.



LLM-as-a-Judge: https://arxiv.org/abs/2306.05685 — judge bias and human validation for open-ended extensions.



Databricks KARL: https://www.databricks.com/sites/default/files/2026-03/karl.pdf — knowledge-agent cost–quality and latency–quality presentation, particularly Figure 1 and Appendix B. It is an agent study, not a fixed-context SQL baseline.



Databricks inference metrics: https://www.databricks.com/blog/llm-inference-performance-engineering-best-practices — latency definitions and tokenizer comparability.



Cursor model documentation: https://cursor.com/docs/models-and-pricing — verify Composer access and constraints before inclusion.



Anthropic pricing: https://platform.claude.com/docs/en/about-claude/pricing — verify eligible model IDs and prices at execution time.

Create references.bib from verified author/title/version metadata. Capture access dates and paper versions. Never invent bibliographic fields or treat old leaderboard positions as current claims.

3. Two distinct difficulty axes

Do not call all four stages BIRD tasks, and do not redefine BIRD difficulty.







Axis



Labels



Meaning





Dataset difficulty



BIRD's original simple/moderate/challenging labels, if present



Difficulty of an individual SQL question





Application stage



SQL, widget, research, Power BI



Complexity of the requested application workflow

A SQL-stage task can itself be challenging. Widget, research, and Power BI cases derived from BIRD are custom extensions, not official BIRD benchmark results.

4. Model cohort and access checks

Start with 3–4 economical models and one stronger reference model. Candidate families: OpenAI GPT-4o mini as a historical anchor if still available; a current OpenAI small model; an Anthropic Haiku-tier model; a Google Flash-tier model or a documented open-weight SQL/coding model. The exact IDs are selected only after live availability checks. Avoid oversizing the first experiment.

For each candidate, save provider, exact model ID/snapshot, endpoint, API/SDK version, access date, region if known, input/output/context limits, reasoning controls, structured-output/tool support, retention restrictions, and dated pricing sources. Do not assume an economical proprietary model has a disclosed small parameter count. Describe the cohort as cost/latency oriented and publish its selection criteria.

Cursor is a product environment as well as a model provider. Include Composer in the core cohort only if a documented, permitted, automatable model endpoint exposes sufficiently controlled prompts, outputs, usage, and cost. If only Cursor-agent access is available, put it in a separate system-level exploratory track, recording tool access, hidden-context limitations, environment, and billable usage. Do not assume OpenAI-compatible access or compare subscription fees with metered API token costs. Exclude unavailable candidates with a documented reason; never silently substitute a model.

5. Dataset, split, and leakage policy





Inventory the local BIRD tree without modifying it. Find question files, evidence fields, metadata, database files, difficulty labels, official evaluator, README, and licenses. Write a dataset manifest with hashes and observed counts by database/difficulty.



Pin the exact release. Check for legacy, corrected, or newer development releases; do not mix them.



Use training data for prompt development where feasible. If only public dev is available, freeze a tuning subset and a separate final evaluation subset before iteration. Prefer database-disjoint tuning/evaluation when sample sizes permit; disclose limitations and publish assignments. Report both database and question counts.



A full public-dev run is a useful reference but remains a dev result, especially if any part was used for tuning. A held-out part of public dev is not an untouched official hidden test. Do not claim state of the art from it.



Build a small smoke set first, then a stratified pilot, then the frozen final set. Log the random seed and selection code; preserve natural split proportions for the final headline score or clearly report reweighting.



Keep gold SQL and gold results in an evaluator-only location. They must not enter prompts, context builders, schema selection, examples, caches used by generation, or repair feedback.



Generate database-level context from permitted schema, metadata, and database inspection. Question-conditioned retrieval may use only the question and permitted context. Query logs must come from independently authorized sources or training-only material with documented provenance, never held-out gold SQL.



Public BIRD may have appeared in model training. Disclose contamination uncertainty. Add separately labeled fresh synthetic or consented private tasks later for external validity; never blend them into official BIRD scores.

6. Context experiment: the core factorial design

Run the same frozen questions through every eligible model in every applicable context arm. Keep question text, output contract, tool policy, and generation budget fixed within each matched comparison.







Arm



Context supplied



Purpose





C0



Database schema/DDL only



Minimal baseline





C1



Schema plus released BIRD database/table/column descriptions



Metadata baseline





C2



C1 plus generic automated profiling/enrichment



Controls for enrichment in general





C3



C1 plus ValuePulse-generated context



Measures incremental ValuePulse enrichment





C4



ValuePulse replacement context built from the same allowed sources



Tests the user's replacement-context scenario

Run evidence-off as the primary practical track. If evidence is available, add a separately reported evidence-on track, giving the identical evidence to every compared arm/model. Treat it as a question-specific information advantage; never give it only to one method. Preserve empty-evidence cases.

Publish the complete source inventory for C2–C4: descriptions, relationships, semantic metrics, value examples, profiling statistics, glossary mappings, join guidance, or other fields actually available. Label human-authored semantic information explicitly. If ValuePulse has richer source information, the experiment estimates the benefit of extra information plus processing, not processing alone.

Run two views:





Natural context: each method's actual output, showing practical quality and total cost.



Budget-matched context: a common character/byte budget and deterministic selection policy; record actual per-model token counts. This helps distinguish context quality from context volume. Do not claim identical tokens across tokenizers.

Optional ablations after the core result: remove glossary, relationships, profiles, or semantic metrics one at a time; shorten context; add irrelevant metadata; move relevant context. Predeclare which are confirmatory and which are exploratory.

Export a static ValuePulse context snapshot for the reproducible primary experiment. If product internals cannot be open sourced, publish permitted exported context plus an adapter interface and clearly state that rebuilding proprietary context is not independently reproducible. A live dynamic-context track can be secondary, with retrieval latency and versioned traces.

7. Stages and scoring

Stage A — SQL generation: first release and primary paper

Input: a BIRD question plus the context arm. Output: one SQL statement in a frozen output format. Start with one generation call and no repair or agent tools. Use the dataset's native SQL dialect and database engine.

Primary quality metric: official BIRD execution accuracy (EX), using the pinned official evaluator and its semantics. Compare executed results, not SQL-string identity. A different query can be correct. Publish syntax/execution failures, timeouts, wrong results, context overflow, refusals, and provider failures separately. Never drop failed questions to improve the score.

Document comparator behavior around ordering, duplicates, NULLs, numeric tolerances, and empty results. Add secondary semantic diagnostics or curated perturbation tests where feasible, but label them separately from official EX. Check suspicious gold annotations manually under a blinded, logged adjudication process; preserve official scores and publish sensitivity analysis rather than silently changing gold.

Report EX overall, per database, per original difficulty, and per observed domain mapping. Report micro accuracy and macro-by-database accuracy with denominators. Any VES/R-VES metric is optional and must follow the exact pinned protocol; database query efficiency is distinct from LLM response latency.

After the one-shot experiment, optionally add a bounded tool/repair track with identical repair policy, visible error feedback, call/token limits, and timeout budget. Report its incremental quality and all added costs separately.

Stage B — Tool and widget selection: custom extension

Freeze 30–50 initial cases derived from permitted analytics questions, balanced across chart needs. Define tool schemas such as run_readonly_sql, get_metric_definition, list_widgets, and create_widget. Freeze a widget catalog and renderer. Use equivalent schemas and tool budgets across providers; record provider-specific schema transformations.

Gold is an acceptance specification, not necessarily a single chart: correct metric, aggregation, dimensions, units, filters, valid widget choice(s), SQL/result bindings, labels, and rendered usability. Score schema validity, valid tool arguments, correct data, chart appropriateness, end-to-end success, number of calls, latency, and cost. A pretty chart backed by wrong numbers fails data correctness. Capture artifact JSON and render screenshots when possible.

Stage C — Research answer: custom extension

Freeze 20–30 multi-part analytical cases with versioned evidence and a finite evidence scope. Require an answer containing findings, calculations, citations to query/evidence IDs, uncertainty, and limitations. Include unanswerable cases. Do not enable uncontrolled web browsing in the primary comparison.

Gold is a claim/evidence specification: required facts, numeric checks, acceptable conclusions, known unsupported claims, and required abstentions. Score factual correctness, numerical correctness, citation support, coverage, unsupported-claim rate, and task completion. Blind human reviewers to model and context arm. If using LLM judges, use a frozen rubric, randomize answer ordering, validate against humans, report disagreement, and account for judging costs separately. Do not equate lengthy output with research quality.

Stage D — PulseBI report creation: custom end-to-end extension

Specify a PulseBI report within a reproducible project format supported by the pinned toolchain, plus semantic model, measures, relationships, and data bindings. Distinguish a Desktop report from a Power BI Service dashboard. Verify current PBIP/PBIR/TMDL support and required Windows/Power BI environment before implementation; do not promise a valid PBIX from an unvalidated generator.

Acceptance gates: artifact parses; opens in the pinned Power BI environment; connects/refreshes against the frozen data snapshot; measures produce expected values; visuals bind correctly; required pages/filters/interactions work; reviewer confirms usability. Report each gate and all-up success. Static file checks alone do not establish a working Power BI report. If runtime validation is unavailable, label output generated but not runtime validated and do not count it as an end-to-end success. Keep mock widget output distinct from an actual Power BI artifact.

8. Latency, cost, and fairness protocol

Use a common orchestration layer with direct provider adapters. For every call capture monotonic timestamps for request start, first event, first visible answer content, and completion when observable. Report unavailable timing fields as null, not inferred values. Hidden reasoning is not a visible answer token.

Track separately:





Model generation latency, including the provider-facing request path.



Context retrieval/build latency, tool latency, SQL execution latency, and total user-task latency.



Median, p90/p95 where sample sizes support them, and timeout/error rates. Record sample sizes; do not make stable tail claims from tiny pilots.



Billable input, output, cached, and reasoning token fields as actually exposed; avoid double-counting reasoning tokens included in provider output totals.



Inference cost, context-build cost, runtime retrieval/tool cost, and evaluation/judge cost as separate ledgers.

Cost per successful task = total task-serving cost across all attempts / number of tasks meeting the predefined success criterion. Report undefined if there are zero successes. Include retries and failures in the numerator. Also report cost per attempted task and prices per million input/output tokens with effective dates.

For context enrichment, show online inference cost, one-time per-database preparation cost, and amortized totals at explicit reuse counts such as 1, 100, 1,000, and 10,000 tasks. Any break-even calculation must state its assumptions.

Primary track: standardized low concurrency, online requests, no batch discount, controlled cache policy, no silent provider fallback. Log automatic caching where it cannot be disabled. Randomize/interleave models and arms across time blocks. Keep warm-up requests outside measured results but inside the spend ledger. Fix task/output budgets; record truncation. Reasoning-effort settings are not inherently equivalent across models, so document them and run sensitivity checks rather than assert equality.

Repeat the pilot three times per model/arm/question when affordable, then select final repetitions using observed variability and the smallest meaningful paired accuracy difference. Show first-attempt/pass@1 results separately from retries; do not use best-of-N as pass@1. Freeze operational-retry rules (e.g., transport errors only) before final runs.

9. Analysis plan

Pre-register comparisons before final evaluation: C3 versus C1, C3 versus C2, C4 versus C1, and evidence-on versus evidence-off, within each model. Report percentage-point accuracy changes and cost/latency deltas with 95% confidence intervals. Use paired resampling of the same questions; account for clustering by database and repeated runs. With few databases, acknowledge wide cluster uncertainty and show per-database results. McNemar's test can supplement a fixed paired binary run; correct for multiple confirmatory comparisons and emphasize effect sizes.

Do not treat repeated generations of one question as independent new questions. Fit a mixed-effects model only if justified by sample size and expertise. Keep exploratory analyses clearly labeled.

Produce cost–quality and latency–quality scatterplots plus tables of configurations meeting explicit quality/latency targets. Show Pareto-efficient configurations without asserting one universal winner. A stronger reference model estimates the remaining quality gap and helps test whether context narrows it.

Required error taxonomy: schema/table linking, column linking, joins, aggregation/grouping, filter/value grounding, dates, NULLs, ordering/limits, business semantics, tool misuse, evidence misuse, hallucination, invalid format, provider failure, timeout. Blind manual review to configuration where practical.

10. Reproducibility and publication package

Suggested repository: valuepulse-context-bench.

README.md
CLAUDE.md
LICENSE
THIRD_PARTY_NOTICES.md
CITATION.cff
pyproject.toml
uv.lock
.env.example
configs/{models,contexts,experiments}/
data/manifests/
data/splits/
data/custom_tasks/
contexts/{generic,valuepulse}/
prompts/
src/{datasets,providers,context,evaluation,tools,analysis}/
tests/
scripts/
runs/<run_id>/{manifest.json,requests.jsonl,responses.jsonl,scores.jsonl,costs.jsonl}
reports/{tables,figures,error_analysis}/
paper/{paper.md,references.bib,appendix.md}
docs/{protocol.md,data_card.md,model_registry.md,reproduction.md,decisions.md}

Every run manifest must capture git commit and dirty diff, dependency lock hash, machine/region, UTC times, dataset/evaluator hashes, split IDs, seed, model/provider snapshots, context/prompt hashes, budgets, cache/retry policy, price snapshot, and exclusions. Each question record must contain a globally unique key built from dataset release/split/database/question ID, original question and labels, evidence mode, context sources and exact serialized context, raw visible request/response, parsed SQL or artifact, tool traces, usage/timing fields, evaluator outcome, and failure category. Link rather than unnecessarily duplicate shared contexts.

Never request or claim access to private chain-of-thought. Save visible provider outputs and exposed reasoning summaries only where permitted. Redact credentials/headers/secrets and use public or authorized data. If provider terms restrict redistribution of raw outputs, document the restriction and publish the maximum permitted reproduction records; do not promise unrestricted release.

Separate code license from dataset and generated-output licensing. Preserve BIRD attribution and applicable share-alike obligations for derived data. Prefer download scripts, hashes, and permitted lightweight context exports over committing large raw databases. Supply a provenance map for every redistributed artifact.

Publish a Markdown research paper on GitHub with abstract, introduction, related work, dataset, methods, preregistered hypotheses, results, ablations, error analysis, limitations, reproducibility, and references. All tables and figures must be generated from recorded runs. Add a tagged release and optional archival DOI when actually available. LinkedIn should link to the release and communicate measured findings, uncertainty, and scope; never call it peer reviewed unless it is.

11. Milestones and gates







Milestone



Deliverable



Exit condition





M0: inventory



Dataset report, source/license notes, available model registry



Local paths and artifacts verified; gaps documented





M1: offline harness



Adapters, logging, scoring, mock provider, tiny fixture DB



End-to-end offline smoke run; deterministic resume; no gold leakage





M2: paid pilot



Proposed 60 stratified questions × 3 models × 3 arms × 3 repeats = 1,620 generation calls before retries



Explicit spend cap configured; estimate and uncertainty documented; results reconciled





M3: core study



Frozen final split across eligible models and declared arms



Preregistered protocol; complete logs; no selective reruns





M4: first publication



SQL/context report and reproducible release candidate



All reported numbers trace to logs; reproducibility run succeeds





M5: extensions



Widget → research → Power BI, separate releases



Each stage has valid acceptance tests and auditable artifacts

Pilot arms: C0, C1, C3, evidence-off. Add C2 and C4 before making claims about ValuePulse-specific enrichment or replacement. Pilot subsets must be outside the final confirmatory evaluation where feasible. Determine the final question count/repeats from pilot variability and budget rather than treating the pilot size as statistically sufficient.

Budget formula: sum over configurations and questions of repetitions × expected billable request cost, plus context preparation, permitted retries, tools, and judge costs. Use measured pilot usage and dated prices for the final estimate. Implement a hard dollar/token/request cap and a pre-call reservation based on configured maximum usage, with concurrent reservations and restart-safe bookkeeping. If no positive budget is configured, refuse paid calls and continue offline work.

12. Paste this instruction into Claude Code

You are implementing a reproducible open-source research benchmark for ValuePulse.ai. Follow this document as the research protocol. Implement in stages; do not fabricate results or silently resolve methodological changes.

Start by reading repository instructions and inspecting ~/local-databases/bird/ read-only. Locate the real BIRD release, schemas, database descriptions, questions, evidence, difficulty labels, gold SQL, evaluator, and licenses. Produce docs/inventory.md with actual counts and checksums. If the path is missing, report it and implement against a tiny synthetic fixture until the correct path is supplied. Do not recursively inspect unrelated user files or overwrite any existing dataset/repository.

Use Python with a locked environment unless the existing repository requires another language. Create a CLI with these intended commands (adapt syntax to the chosen implementation and document it):

uv run vpbench inventory --dataset-root ~/local-databases/bird/
uv run vpbench validate --config configs/experiments/pilot.yaml
uv run vpbench build-context --config configs/experiments/pilot.yaml
uv run vpbench estimate --config configs/experiments/pilot.yaml
uv run vpbench run --config configs/experiments/pilot.yaml --dry-run
uv run vpbench run --config configs/experiments/pilot.yaml --max-cost-usd <explicit-cap>
uv run vpbench score --run-id <run-id>
uv run vpbench report --run-id <run-id>

Implement first: dataset loader; immutable split manifest; evaluator-only gold isolation; schema/BIRD/ValuePulse context adapters; provider interface with mock implementation; run logging; cost estimation and cap; resume; official evaluator integration; report generation. Require an exported ValuePulse snapshot or implement a clearly labeled unconnected adapter. Do not invent ValuePulse API endpoints, widget APIs, or product features.

Provider adapters must preserve exact messages and provider options, expose usage and streaming timing where available, and distinguish unsupported parameters. Use direct documented APIs for core comparisons. Verify current models/prices from official sources before a live call. Composer is optional pending access verification; isolate a Cursor-system track if equivalent direct access is unavailable.

Use environment variables for credentials and never print them. Paid calls require an explicit positive cap; if missing, finish offline implementation, tests, and a reviewable estimate. Do not stop all work just because credentials, ValuePulse exports, Power BI runtime, or a budget are missing. Document blocked dependencies and proceed with independent components. Do not publish, create a public repository, upload data, or post on LinkedIn as part of implementation unless separately instructed.

Execute model-generated SQL only against isolated, read-only database snapshots, with engine-level write denial, statement validation, time/memory/result limits, and no network-capable extensions. A SELECT can still be expensive, so enforce execution limits. Preserve the source databases unchanged.

Write meaningful tests for evaluator integration, alternate correct SQL, wrong results, syntax errors, timeouts, logging completeness, usage-cost reconciliation, hard-budget enforcement under concurrency, resume/idempotency, dataset split integrity, and gold leakage prevention. Test output truncation and provider failures. The offline smoke test must work without API keys and must label mock results so they cannot enter published tables.

Keep docs/decisions.md and docs/experiment_log.md current. Never silently change a prompt, context, model, evaluator, or pricing table inside a run. Changes create a new configuration hash/run. Failed/resumed calls remain auditable and billed duplicates remain in the cost ledger. Checkpoints must not duplicate successful attempts.

After implementation, provide: files changed; commands actually executed and their outcomes; verified dataset/model inventory; tests; reproduction instructions; budget estimate; unresolved dependencies; and the next concrete milestone. Begin with M0 and M1 only. Prepare M2 for execution once access and a budget are configured. Do not let the widget/research/Power BI extensions delay a credible SQL/context first release.

13. Decisions still to configure





Correct local dataset path and release, if different from the supplied path.



ValuePulse export format and which context components can be publicly shared.



Three initial economical API models, one stronger reference, and provider credentials.



Pilot and full-study spend limits; desired quality floor and latency target.



Generic enrichment baseline implementation and permitted source information.



Final split/repetition plan after pilot analysis.



Power BI validation environment and report acceptance specification for the later stage.

These are execution configuration items, not reasons to postpone the offline harness or dataset inventory.

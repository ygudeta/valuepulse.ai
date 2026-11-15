# ContextLift Bench: does richer context let small models do enterprise analytics?

Study run Nov 13–14, 2026. Every number below comes from `docs/RESULTS.md`, which is generated from the run records
(`vpbench final`). Pilot numbers: `docs/pilot-results.md`. Plan and decisions: `PLAN.md`, `docs/decisions.md`.

## Summary

- **On BIRD text-to-SQL, ValuePulse context did not beat BIRD's own column descriptions.** Without question hints, adding
  the exported ValuePulse context to BIRD's descriptions (C3) changed accuracy by −1.6, 0.0 and +2.4 points for
  Claude Haiku 5.5, GPT-6 Luna and Composer 2.5, none distinguishable from zero.
- **ValuePulse context alone is worse than BIRD's descriptions** (C4: −5.6 to −9.6 points), and significantly worse at
  equal size for Luna and Composer (C4m: −12.0 and −7.2).
- **Volume is not the lever.** C3 trimmed to the size of C1 scored slightly above full C3 for every model (+1.6 to +4.8 vs
  C1, not significant): the extra ~10K tokens dilute rather than help.
- **Generic automated profiling (C2: types, null rates, frequent values) was the only context to beat C1 clearly**, and
  only for Composer (+6.4 points), at a third of C3's cost.
- **With BIRD's question-specific hints, more context mostly hurts:** C3 cost Luna 7.2 points.
- **Cost:** C3 costs 3–5× more per correct answer than C1 (Haiku $0.0043 vs $0.0009; Luna $0.0027 vs $0.0006; Composer
  $0.0182 vs $0.0083). Composer is 2–3× slower than Haiku/Luna with long tails (p90 9–13 s).
- **Model ranking:** the three small models are within a few points of each other on SQL; Haiku is the most accurate
  overall, Luna the cheapest, Composer the most expensive and slowest.

- **Deep research: ValuePulse's research mode scored below a plain research loop on every model.** Graded blind
  (0–10), the plain loop with BIRD's descriptions averaged 5.1 / 4.5 / 4.0 (Haiku / Luna / Composer) against 3.4 / 2.9 /
  2.9 inside ValuePulse, and took 15–80 s per answer against about 2–2.5 minutes. On R1 the context already held a ready
  `problem_loan_rate` (status B/D, synonym "default rate"), yet the research agent invented a "repayment-burden" proxy
  (0.9 vs 4.1): the agent did not use context it had.
  It matched the baseline only where no coded values matter (R4, 6.1 vs 6.1).
- **Dashboards inside ValuePulse were usable but imperfect:** 5.4 / 4.7 / 3.8 out of 10, with 73% / 60% / 58% of the
  required checks met, built in 1.5–2 minutes. Totals and the default rule were often exactly right (682 loans,
  $103.3M); typical misses were the wrong grain (district instead of region) and charts that do not answer the brief
  (B3 constructor performance: 2.8).
- **Re-test (fresh questions): value dictionaries did not help as delivered.** Adding stored values and AI-drafted
  meanings to ValuePulse's context changed accuracy by 0.0 / −4.0 / +4.0 points; a plain 4K-token generic profile beat
  it for every model by 7–14 points. The value facts help (Composer +14 on value-dependent questions), but inside a
  14K-token semantic model they are drowned out.
- **Re-test 2 (fresh questions): building on observed data helps; lean beats profile-first.** Generating measures from
  each column's observed profile added +4.5 points across models; a lean layout (profile, joins, measures) is the best
  ValuePulse context and the new default; putting the profile first did not help (−1.6). The gap to a plain generic
  profile shrank from 10.7 to 4.8 points.
- **Re-test 3: bigger models don't close the gap.** Sonnet 5.5 and GPT-6.1 Sol trail the generic profile with
  ValuePulse lean context by 4–5 points, like the small models; they add only 2–11 points over Haiku and Luna for 16–20×
  the cost per correct answer.
- **Re-test 4: certified meanings help; bulk hurts.** With BIRD's human text as certified descriptions, ValuePulse
  gains 2.4–5.3 points over its AI-only versions and roughly matches BIRD descriptions, but still trails the compact
  generic profile by 2.4 points: the extra ~11,000 tokens of generated dimensions and measures cost accuracy.
- **Re-test 5: certification is the largest lever.** On fresh questions, certified ValuePulse (lean, question-matched
  measures) matches the generic profile and BIRD descriptions and beats AI-only ValuePulse by 4.8 points, at ~43% lower
  cost than sending every measure. In deep research, a certified-KPI catalog fixed the default-rate and thrombosis
  questions but the overall gain (+0.3 / 10) is within noise.
- **Total measured spend: about $83** (including re-tests of $9.69, $9.98 and $25.11) (SQL $14.77, re-test $9.69, research baseline $0.86, ValuePulse runs $8.20,
  grading $0.85, pilot $1.80).

## What was compared

| | |
|---|---|
| Models | Claude Haiku 5.5 (Anthropic API), GPT-6 Luna (OpenAI API), Cursor Composer 2.5 (Cursor SDK, tools off, empty sandbox, fast mode off) |
| SQL tasks | 125 BIRD dev questions (frozen, seeded, all 11 databases; 76 simple / 38 moderate / 11 challenging), native SQLite, official EX rule |
| Context arms | C0 schema · C1 + BIRD descriptions · C2 + generic profile · C3 + ValuePulse · C4 ValuePulse only · C2m/C3m/C4m trimmed to C1's size |
| Evidence | off (primary, the enterprise case) and on (BIRD's hints), same for every arm |
| Research / boards | 6 research questions and 4 dashboard briefs on the same databases, 3 repeats, graded blind against reference answers |
| Spend | about $27 total: SQL $14.77 · research baseline $0.86 · ValuePulse runs $8.20 (Haiku $1.26, Luna $0.60, Composer $6.34) · grading $0.85 · pilot $1.80 |

## Text-to-SQL results

No question hints (evidence off), BIRD execution accuracy, 95% interval over databases:

| Context | Haiku 5.5 | GPT-6 Luna | Composer 2.5 |
|---|---|---|---|
| C0 schema | 53.6% | 46.4% | 48.0% |
| C1 + BIRD descriptions | 56.8% | 53.6% | 52.8% |
| C2 + generic profile | 54.4% | 56.0% | **59.2%** |
| C3 + ValuePulse | 55.2% | 53.6% | 55.2% |
| C4 ValuePulse only | 51.2% | 44.0% | 46.4% |
| C3m (C3 trimmed to C1 size) | 58.4% | 56.8% | 57.6% |

Paired change vs C1 on the same questions (points; `*` = 95% interval excludes zero):

| | Haiku 5.5 | GPT-6 Luna | Composer 2.5 |
|---|---|---|---|
| C2 − C1 | −2.4 | +2.4 | **+6.4 \*** |
| C3 − C1 | −1.6 | 0.0 | +2.4 |
| C4 − C1 | −5.6 | −9.6 | −6.4 |
| C3m − C1 | +1.6 | +3.2 | +4.8 |
| C4m − C1 | −6.4 | **−12.0 \*** | **−7.2 \*** |

With BIRD's hints (evidence on) every model gains 8–14 points, and context differences shrink; C3 is significantly
worse than C1 for Luna (−7.2) and ValuePulse-only is worse for Haiku (−8.8). Full tables, cost per correct answer,
latency and difficulty splits: `docs/RESULTS.md`.

Reading the pattern:
- BIRD's descriptions spell out what each code means and the units (loan status A–D one by one; Thrombosis 0–3 where 1 is
  the *most* serious; amounts in US dollars). ValuePulse's context encodes codes only inside generated metrics (B+D =
  "problem", 0 vs non-zero), cuts descriptions at 60 characters and omits units, so questions about a single code or a
  unit are not answerable from it. Its strengths, explicit joins and ready metrics, matter less on BIRD's questions.
- Some values are in neither: `'No Colour'` (missing eye colour) appears only in the generic profile (C2).
- Error review (pilot, confirmed on spot checks): ValuePulse's derived fields pull models toward reshaping answers
  (e.g. `DATE()` around a timestamp), which BIRD's exact-match rule counts as wrong.
- The size-matched arms show the effect is not about prompt length alone: at equal size ValuePulse-only context is still
  clearly worse than BIRD's descriptions.

## Re-test: value dictionaries (Nov 14, pre-registered)

After the main study, ValuePulse's SQL context gained, per column, its full description, unit and (for categorical
columns) every stored value with an AI-drafted meaning. Design and expectations were written down before the run
(`docs/retest-plan.md`) and tested on 125 **fresh** BIRD questions (`final2`), 2,625 calls, $9.69.

| No hints, fresh questions | Haiku 5.5 | GPT-6 Luna | Composer 2.5 |
|---|---|---|---|
| Schema only | 49.6% | 40.0% | 48.0% |
| + BIRD descriptions (C1) | 52.0% | 46.4% | 47.2% |
| + generic profile (C2) | **56.8%** | **52.8%** | **53.6%** |
| ValuePulse before (C4n) | 46.4% | 43.2% | 42.4% |
| ValuePulse + value dictionaries (C4v) | 46.4% | 39.2% | 46.4% |
| BIRD descriptions + ValuePulse + values (C3v) | 48.8% | 46.4% | 47.2% |

Pre-registered comparisons (paired, points, 95% CI, `*` = excludes zero): the change itself (C4v − C4n) 0.0 / −4.0 /
+4.0; ValuePulse alone vs BIRD descriptions (C4v − C1) **−5.6\*** / −7.2 / −0.8; vs generic profile (C4v − C2)
**−10.4\* / −13.6\* / −7.2\***.

**The expectation was not met.** Value dictionaries did not measurably improve ValuePulse's context, and ValuePulse
alone still trails both BIRD's descriptions and a plain generic profile.

What the data says about why:
- **The information helps; the delivery doesn't.** On the 29 questions that filter on a listed value, the dictionaries
  lifted Composer from 34.5% to 48.3% and Luna from 34.5% to 37.9% (Haiku 41.4% → 37.9%; n = 29, indicative only).
- **Size and noise dominate.** The generic profile gives the same kind of facts (types, frequent values, ranges) in
  about 4,100 tokens and wins for every model; ValuePulse with values is about 14,500 tokens, most of it generated
  measures and derived dimensions. The main study pointed the same way (C3 trimmed to C1's size beat full C3).
- **Split-to-split variation is large:** BIRD descriptions beat schema-only by 3–7 points on `final` but only 1–6
  (and −0.8 for Composer) on `final2`, so single-split differences under about 5 points should not be read as real.

Next step this points to (not yet tested): a **lean ValuePulse context** for SQL generation (physical columns with
descriptions, units and value lists, plus joins) and the generated measures only when a question needs one. That is
what the generic profile already approximates, with ValuePulse adding certified meanings and verified joins on top.

## Re-test 2: profile-informed generation and layout (Nov 14, pre-registered)

ValuePulse now profiles every column (rows, empty %, distinct, range, detected format) and refreshes value dictionaries
in the table pipeline, right after classification; measure, dimension and KPI generators must build on the observed
values and formats. The 11 products were rebuilt this way and tested on 125 more **fresh** questions (`final3`),
2,625 calls, $9.98. Design: `docs/retest2-plan.md`.

| No hints, fresh questions | Haiku 5.5 | GPT-6 Luna | Composer 2.5 |
|---|---|---|---|
| Schema only | 60.8% | 45.6% | 51.2% |
| + BIRD descriptions (C1) | **66.4%** | 52.8% | 55.2% |
| + generic profile (C2) | 61.6% | **54.4%** | **61.6%** |
| ValuePulse + values, re-test 1 version (C4v) | 55.2% | 43.2% | 47.2% |
| Rebuilt from profile, classic order (C4c) | 58.4% | 49.6% | 51.2% |
| Rebuilt, profile first (C4p) | 52.8% | 48.8% | 52.8% |
| Rebuilt, lean (C4l) | 60.8% | 52.0% | 50.4% |

Pooled over the three models (375 paired questions, 95% CI):

| Comparison | Change (points) | Expectation |
|---|---|---|
| Profile-informed rebuild vs re-test-1 version (C4c − C4v) | +4.5 (−1.0 to +11.7) | met in direction for all models, not significant |
| Profile first vs classic (C4p − C4c) | −1.6 (−3.7 to +0.3) | **not met** (Haiku −5.6, significant) |
| Lean vs classic (C4l − C4c) | +1.3 (−1.3 to +3.8) | met in direction |
| Lean vs profile first (C4l − C4p) | **+2.9 (+0.5 to +5.4)** | met |
| Lean vs BIRD descriptions (C4l − C1) | −3.7 (−8.5 to +2.5) | close; not distinguishable |
| Gap to generic profile: re-test-1 version → lean | −10.7 → **−4.8** | **met** (more than half closed) |

Takeaways: building measures and dimensions on observed data helps (+4.5 across models); putting a long profile block
first does not (it pushes the measures the model uses further away); a lean context (profile, joins, measures; no
derived dimensions) is the best ValuePulse layout and the cheapest per correct answer, and is now ValuePulse's default.
The generic profile is still 4.8 points ahead at a third of the size: trimming measures to those a question needs is the
next lever.

## Re-test 3: larger models (Nov 14, pre-registered)

Claude Sonnet 5.5 (ValuePulse's production SQL model) and GPT-6.1 Sol ($2 / $10 per 1M tokens each) on the same 125
questions as re-test 2, 1,250 calls, $25.11. Design: `docs/retest3-plan.md`.

| No hints, `final3` | Haiku 5.5 | GPT-6 Luna | Composer 2.5 | **Sonnet 5.5** | **GPT-6.1 Sol** |
|---|---|---|---|---|---|
| Schema only | 60.8% | 45.6% | 51.2% | 65.6% | 56.8% |
| + BIRD descriptions | 66.4% | 52.8% | 55.2% | **68.8%** | **60.8%** |
| + generic profile | 61.6% | 54.4% | 61.6% | 68.0% | **60.8%** |
| ValuePulse classic | 58.4% | 49.6% | 51.2% | 60.8% | 55.2% |
| ValuePulse lean | 60.8% | 52.0% | 50.4% | 63.2% | 56.8% |
| Lean − generic profile (points) | −0.8 | −2.4 | −11.2\* | −4.8 | −4.0 |
| Cost per correct, lean | $0.0035 | $0.0026 | $0.020 | $0.061 | $0.047 |

**Expectations: mostly not met.**
- **Larger models do not close the gap.** ValuePulse lean trails the generic profile by 4.8 (Sonnet) and 4.0 points
  (Sol), about the same as the small models (−4.8 pooled). The long context is not the small models' problem alone.
- **Lean still beats classic** for both (+2.4, +1.6), so lean stays the right default at every size.
- **Larger models gain less than expected:** Sonnet is 2–5 points above Haiku, Sol 4–11 above Luna, for 16–20× the cost
  per correct answer. With BIRD descriptions, Sonnet reaches 68.8% at $0.013 per correct answer against Haiku's 66.4%
  at $0.0008.

What this means for ValuePulse: the remaining gap is in the content of the context, not the reader. Better models will
not compensate for it; trimming generated measures to what a question needs and keeping value meanings and observed
facts close to the columns are the levers. For the price, small models with lean, well-described context are the
better buy for SQL.

## Re-test 4: certified ValuePulse (Nov 14, pre-registered)

BIRD's human-written descriptions were treated as ValuePulse's person-certified column descriptions (in memory, no
column marked in ValuePulse), with ValuePulse's observed profile and values, then dimensions, measures (facts) and
joins, in that order. Small models, same 125 questions as re-tests 2–3, 375 calls, $2.05. Design: `docs/retest4-plan.md`.

| Same 125 questions, no hints | Haiku 5.5 | GPT-6 Luna | Composer 2.5 | Pooled |
|---|---|---|---|---|
| + BIRD descriptions (C1) | **66.4%** | 52.8% | 55.2% | 58.1% |
| + generic profile (C2) | 61.6% | **54.4%** | **61.6%** | **59.2%** |
| ValuePulse lean, AI only (C4l) | 60.8% | 52.0% | 50.4% | 54.4% |
| **ValuePulse certified (C4x)** | 60.8% | 51.2% | 58.4% | 56.8% |

Pooled (95% CI): vs AI-only lean **+2.4 (+0.8 to +4.0)**, vs AI-only classic **+3.7**, vs AI-only profile-first
**+5.3**; vs BIRD descriptions −1.3 (n.s.); vs generic profile **−2.4 (−4.5 to −0.3)**. Expectation (C4x ≥ C1 and ≥ C2,
+3 over lean) **mostly not met**.

What it shows: certification clearly helps (every ValuePulse variant gains 2.4–5.3 points with certified meanings).
The remaining gap to the generic profile comes from the extra material, not the descriptions: C2 holds the same BIRD
text plus a compact profile (~4,100 tokens); certified ValuePulse adds ~11,000 tokens of dimensions, measures and joins
and scores 2.4 points lower. On these questions, generated dimensions and measures cost accuracy. The configuration
this points to: certified meanings + observed profile + verified joins, with measures only when a question asks for a
metric.

## Re-test 5 and research check: per-task context (Nov 14, pre-registered)

**SQL** (fresh `final4`, small models, 1,875 calls, $6.23; design `docs/retest5-plan.md`). PulseIQ SQL now gets the
lean layout with only the measures its question needs (business and certified metrics always).

| Fresh `final4`, no hints | Haiku 5.5 | GPT-6 Luna | Composer 2.5 | Pooled | $ / correct (Haiku) |
|---|---|---|---|---|---|
| BIRD descriptions | 58.4% | 47.2% | 54.4% | 53.3% | 0.0009 |
| Generic profile | 61.6% | 52.8% | 51.2% | 55.2% | 0.0014 |
| Certified ValuePulse, everything | 59.2% | 52.0% | 54.4% | 55.2% | 0.0047 |
| **Certified ValuePulse, lean + matched measures** | 57.6% | 52.0% | 53.6% | **54.4%** | **0.0027** |
| AI-only ValuePulse, lean + matched measures | 55.2% | 45.6% | 48.0% | 49.6% | 0.0027 |

- **Certification is the largest single lever:** certified vs AI-only, same layout, **+4.8 points pooled (+1.9 to +7.8)**.
- **Certified ValuePulse now matches the best alternatives:** −0.8 vs generic profile, +1.1 vs BIRD descriptions
  (both within noise).
- **Question-matched measures keep accuracy (−0.8 vs everything) at ~43% lower cost per correct answer.**
- Expectations: certification > AI-only met; ≥ generic profile met; matched > everything not met (equal, cheaper).

**Deep research** (R1–R6 × 2 repeats × Haiku, Luna; 48 runs inside ValuePulse; design
`docs/research-variants-plan.md`). The planner now sees every column (it saw none for these products), short value
meanings, certified KPIs first (simulated, question-blind steward: top 3 validated KPIs per table) and a rule to prefer
them.

| Graded blind (0–10) | Legacy planner | Certified-KPI planner |
|---|---|---|
| Haiku 5.5 | 4.62 | 4.54 |
| GPT-6 Luna | 2.67 | 3.33 |
| Both | 3.65 | **3.94** (paired +0.29, −0.35 to +0.94) |

Per question: R1 default rate 2.9 → 3.9 (both models now use the certified B/D "problem loan" rate; legacy Luna
measured exposure instead), R3 1.5 → 3.6, R6 4.4 → 5.6; R2 3.1 → 2.2, R4 6.8 → 6.2, R5 3.2 → 2.0. Expectation (+1
point) **not met** overall: the certified catalog fixes the questions it should (R1, R6) but the net gain is small and
within noise. Both variants score above the Nov 14 research runs (Haiku 3.4, Luna 2.9) because the research steps'
SQL now uses the lean, profile-informed context.

## Deep research and dashboards

| Research (6 questions × 3 repeats) | Haiku 5.5 | GPT-6 Luna | Composer 2.5 |
|---|---|---|---|
| Plain loop + BIRD descriptions (C1): overall / facts met / median time | 5.1 / 49% / 15 s | 4.5 / 50% / 18 s | 4.0 / 57% / 83 s |
| ValuePulse research mode (C3) | 3.4 / 47% / 126 s | 2.9 / 39% / 129 s | 2.9 / 48% / 150 s |

| Dashboards (4 briefs × 3 repeats, ValuePulse builder) | Haiku 5.5 | GPT-6 Luna | Composer 2.5 |
|---|---|---|---|
| Overall / required checks met / median build time | 5.4 / 73% / 88 s | 4.7 / 60% / 97 s | 3.8 / 58% / 118 s |

Per task (mean of all models): research R1 loan risk 4.1 → 0.9, R2 fuel consumption 3.7 → 2.2, R3 pit stops 3.9 → 2.9,
R4 club budgets 6.1 → 6.1, R5 charter schools 3.3 → 2.3, R6 unanswerable cost 6.3 → 3.8 (C1 → C3). Boards: B1 loans 4.6,
B2 fuel sales 6.3, B3 constructors 2.8, B4 community 4.8.

What went wrong inside ValuePulse (from the graders' notes):
- **Context present but not used:** R1 used a payment-to-principal proxy although the context defines a B/D default rate;
  R6 searched diagnosis text for "thromb" and reported zero thrombosis patients although the `thrombosis` column (synonym
  "thrombosis severity") is in the context.
- **Grain drift:** regional questions answered by district (R1, B1).
- **One genuine timeout** (Haiku R2, 20 minutes) and one run that produced only a failure notice.
- The plain loop was not immune: it often gave partial answers, and graders flagged 13 of its 54 answers for human review
  (vs 6 for ValuePulse), so absolute scores carry grader noise; the C1-vs-C3 gap is consistent across all three models.

Graders disagreed enough to flag 25 of 144 graded outputs for human review (listed in `runs/judging/records.jsonl`,
`needs_human_review`). No board baseline exists outside ValuePulse, so boards compare models only.

## What this means for ValuePulse

1. **Add value semantics to the semantic model**: the meaning of each code and the unit per column, full (not
   60-character) descriptions, and frequent values for categorical columns (what BIRD's descriptions and generic
   profiling provide). This is the gap the SQL results point to.
2. **Make research mode use the context it has**: it ignored a ready default-rate metric and a thrombosis column;
   a simple query-and-look loop scored higher.
3. **Keep the context lean**: trimmed C3 did at least as well as full C3; prefer the columns, joins and value meanings a
   question needs over the full model (ValuePulse's question-scoped YAML path exists; it was not tested here).
4. **Engineering fixes made during the study** (all in the ValuePulse backend, with tests):
   - YAML builder swapped `"` for `'`, turning quoted columns into text literals; fixed, plus a deterministic repair of
     misquoted columns before the AI repair step.
   - Table-ID lookup dropped physical-column lists for some products; fixed.
   - OpenAI reasoning models (gpt-5/gpt-6/o-series) could not be called (`max_tokens`, temperature); fixed.
   - A semantic-view rebuild (e.g. a retried pipeline job) erased data-driven joins; fixed and joins restored.
   - Anthropic calls had no timeout; now 6 minutes with one retry.

## Caveats

- **Small samples.** 125 SQL questions give intervals of roughly ±10 points per arm; paired deltas are tighter. Research
  and boards are case studies (6 and 4 tasks).
- **BIRD is public**; models may have seen it. All arms share that exposure.
- **Licence:** BIRD is CC BY-NC 4.0 (academic use). The owner chose to run before hearing from the BIRD team;
  publication waits for their answer.
- **Composer** cannot set max tokens, reasoning effort or temperature and adds ~3.4K tokens of its own instructions per
  call; results are "matched where possible".
- **ValuePulse context was converted to SQLite** by a fixed policy (86% of expressions run on SQLite); the products
  themselves live on Postgres, MySQL, SQL Server and Oracle copies of the BIRD data.
- **Research/boards ran inside ValuePulse on views regenerated once** after the SQL export (same tables and joins,
  different AI-written measures). An overnight Mac sleep inflated some SQL latencies (medians unaffected; p90 slightly)
  and interrupted several ValuePulse tasks, which were re-run.
- **BIRD's descriptions are human-written but not verified, and partly tailored to its questions** (e.g. "incredibly
  powerful" = both Card Kingdom IDs present; a copy-paste error describes `cardKingdomId` as "a list of all the colors").
  They overstate what ordinary documentation gives, so arms that include them (C1, C2, C4x) are upper bounds.
- **Graders are the small models themselves** (cross-graded, never self-graded); items where graders disagree are flagged
  for human review and listed in RESULTS.md.

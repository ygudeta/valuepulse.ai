# Re-test 6: structured column descriptions (pre-registered Nov 16, 2026, before the run)

**Change under test:** each column is rendered BIRD-style instead of as one AI sentence: a short label, unit, observed
facts, values with meanings, an AI-drafted rule of use only where it changes how to query (scale, what zero/empty
means, comparison direction, derivation, constant columns), and what it points to through joins with cardinality
derived from observed keys. Also: numeric quantities no longer get value lists (range only). All AI drafts; nothing
certified.

**Questions:** `splits/final5.json`, 125 fresh questions. Small models (Haiku 5.5, GPT-6 Luna, Composer 2.5), evidence
off, 1,500 calls, cap $10.

| Arm | Context |
|---|---|
| C1, C2 | BIRD descriptions / + generic profile (references) |
| C4w | ValuePulse lean + question-matched measures, today's column sentences (control, same views) |
| C4s | the same with structured columns |

**Primary comparison:** C4s − C4w. Secondary: C4s − C1, C4s − C2.

**Expectation, stated in advance:** C4s > C4w by at least 2 points pooled, recovering part of the 4.8-point
certification gain without a person; C4s closes the gap to C2 to within 3 points. A null result is reported as such.

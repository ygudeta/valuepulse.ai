# Re-test 5: per-task context for single-question SQL (pre-registered Nov 14, 2026, before the run)

**Change under test:** PulseIQ SQL gets the lean layout and only the measures its question needs (business metrics
always; up to 6 generated measures sharing a word with the question; `MeasureMatcher`, ported to the harness).

**Questions:** `splits/final4.json`, 125 fresh questions (final3 informed earlier design choices). Small models
(Haiku 5.5, GPT-6 Luna, Composer 2.5), evidence off, 1,875 calls, cap $8.

| Arm | Context |
|---|---|
| C1, C2 | BIRD descriptions / + generic profile |
| C4x | certified ValuePulse, everything (profile, dimensions, all measures, joins) — re-test 4 |
| C4y | certified ValuePulse, lean + question-matched measures |
| C4z | AI-only ValuePulse, lean + question-matched measures |

**Expectation, stated in advance:** C4y > C4x (less bulk), C4y ≥ C2 pooled, C4y > C4z (certification), C4z ≥ C4l's
earlier gap (closer to C1). A null result is reported as such.

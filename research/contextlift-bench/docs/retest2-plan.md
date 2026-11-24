# Re-test 2: profile-informed generation and context layout (pre-registered Nov 14, 2026, before any run)

**Changes under test (ValuePulse):**
1. Every column gets an observed data profile (rows, empty %, distinct, range, detected text format) and, for
   categorical columns, its value dictionary; this now runs in the table pipeline right after classification.
2. Measure, dimension and KPI generators receive the profile and values and must use observed codes and formats
   (no assumed coding schemes or date formats). The 11 BIRD products' semantic views were rebuilt this way.
3. The SQL context shows the observed facts per column and can order each table three ways.

**Questions:** `splits/final3.json`, 125 fresh BIRD dev questions, disjoint from pilot, `final` and `final2`.

**Arms** (3 models, evidence off, 1 repeat = 2,625 calls, cap $15):

| Arm | Context |
|---|---|
| C0, C1, C2 | schema / + BIRD descriptions / + generic profile |
| C4v | ValuePulse with value dictionaries as in re-test 1 (before profile-informed rebuild) |
| C4c | rebuilt ValuePulse, classic order (measures, dimensions, columns, joins) |
| C4p | rebuilt ValuePulse, profile first (profile, measures, dimensions, joins) |
| C4l | rebuilt ValuePulse, lean (profile, joins, measures; no derived dimensions) |

**Primary comparisons:** C4c − C4v (profile-informed generation), C4p − C4c (ordering), C4l − C4c (leaner),
best of C4c/C4p/C4l − C1 and − C2.

**Expectation, stated in advance:** C4c > C4v; C4p ≥ C4c; C4l ≥ C4p; the best ValuePulse layout reaches C1 and
closes at least half the gap to C2. A null result is reported as such. Caveats as before (public data, single repeat).

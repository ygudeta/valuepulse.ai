# Re-test 4: certified ValuePulse (pre-registered Nov 14, 2026, before the run)

**Owner's question:** if BIRD's human-written descriptions are treated as ValuePulse's person-certified column
descriptions, and ValuePulse adds its observed profile and value lists, dimensions, measures (facts) and joins, how
do the small models do?

**Context (arm C4x):** per table, in this order: columns with the certified description (BIRD text, up to 500
characters), observed profile and value list → dimensions → measures → joins. Same semantic views as re-test 2 (no
rebuild), so the only change from C4c/C4p is the certified text and the order. Overlay applied in memory at export: no
column is marked certified in ValuePulse.

**Models:** Haiku 5.5, GPT-6 Luna, Composer 2.5. **Questions:** `final3` (same 125 as re-tests 2 and 3), evidence off.
375 calls, cap $5.

**Compared with** (already run on the same questions): C1 BIRD descriptions, C2 + generic profile, C4c/C4p/C4l.

**Expectation, stated in advance:** C4x ≥ C2 and ≥ C1 for all three models, and above C4l by at least 3 points pooled.
Caveat: BIRD's text includes question-tailored definitions, so this is an upper bound for certification.

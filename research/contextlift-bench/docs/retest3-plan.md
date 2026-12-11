# Re-test 3: larger models (pre-registered Nov 14, 2026, before the run)

**Question:** do larger models use ValuePulse's long context better than the small ones did?

**Models:** Claude Sonnet 5.5 (ValuePulse's production SQL model) and GPT-6.1 Sol, both $2 / $10 per 1M tokens
(official pricing, read Nov 14). Same settings as the small models: low reasoning effort, identical prompts.

**Questions:** `splits/final3.json`, the same 125 as re-test 2, so results compare directly with Haiku 5.5, GPT-6 Luna
and Composer 2.5 on identical items (a model comparison: no context design is chosen from these results).

**Arms:** C0 schema, C1 + BIRD descriptions, C2 + generic profile, C4c ValuePulse classic, C4l ValuePulse lean.
1,250 calls, cap $40.

**Comparisons:** C4l − C2 and C4c − C2 per model vs the small models' values (−4.8 pooled for lean); C4l − C4c;
large vs small model accuracy and cost per correct answer per arm.

**Expectation, stated in advance:** the gap between ValuePulse and the generic profile shrinks for the larger models
(to within ±2 points), and lean's advantage over classic shrinks; larger models gain 5–15 points over the small ones.
A null result is reported as such.

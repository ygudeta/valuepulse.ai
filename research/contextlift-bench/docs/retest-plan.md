# Re-test: value dictionaries and full column descriptions (pre-registered Nov 14, 2026, before any run)

**Change under test (ValuePulse):** the SQL context now lists, per physical column, its description (marked
`[certified]` when a person wrote it), its unit, and for categorical columns every stored value (up to 30) with row count
and an AI-drafted meaning (`ValueDictionaryService`, component `value-meaning-agent`). Measure descriptions are no longer
cut at 60–80 characters. No person has certified anything yet, so this tests the AI-drafted version.

**Questions:** `splits/final2.json`, 125 BIRD dev questions drawn the same way as `final` and disjoint from it and from
the pilot (nobody has seen results on them).

**Arms** (3 models, evidence off, 1 repeat = 2,625 calls, cap $15):

| Arm | Context |
|---|---|
| C0, C1, C2 | schema / + BIRD descriptions / + generic profile (unchanged) |
| C4n | ValuePulse today without the new column detail (control: same views, same joins) |
| C4v | ValuePulse with descriptions, units and value dictionaries |
| C3n, C3v | the same two with BIRD descriptions added |

**Primary comparisons:** C4v − C4n (does the change help on its own: the undocumented-enterprise case) and C4v − C1
(does ValuePulse alone now match human-written documentation). Secondary: C3v − C1, C4v − C2.

**Expectation, stated in advance:** C4v > C4n for all models; C4v closes most of the gap to C1. A null result is reported
as such. Caveat: the 11 BIRD databases are public, so AI-drafted meanings may draw on the model's memory of them.

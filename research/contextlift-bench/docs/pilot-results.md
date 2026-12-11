# M2 pilot results (Nov 13, 2026)

15 pilot questions (all 11 databases; 7 simple / 5 moderate / 3 challenging) × C0/C1/C3 × 3 repeats × 3 models,
evidence off. 405 calls, **$1.14**; C3 re-run with the fixed ValuePulse context: 135 calls, $0.66. Total **$1.80**
of the $3 cap. Pilot numbers tune the protocol; they are not results (n = 15, confidence intervals around ±25 points).

| Model | C0 schema | C1 + BIRD descriptions | C3 + ValuePulse (v1) | C3 (fixed context) | Median latency | Cost / correct (C1) |
|---|---|---|---|---|---|---|
| Claude Haiku 5.5 | 51.1% | **55.6%** | 42.2% | 40.0% | 1.3–1.6 s | $0.0010 |
| GPT-6 Luna | 35.6% | **42.2%** | 40.0% | 35.6% | 2.4–2.7 s | $0.0005 |
| Composer 2.5 | 48.9% | 44.4% | **55.6%** | 53.3% | 4.1–5.0 s (p90 up to 20 s) | $0.0111 |

What the pilot shows (to test in M3, not claims):
- **C1 (BIRD's own descriptions) helps Haiku and Luna; ValuePulse context (C3) does not, on these 15 questions.** Composer
  is the exception: C3 is its best arm.
- **Why C3 loses (error review):** C3 pushes models toward ValuePulse's derived fields; on q670 Haiku wrapped the right
  answer in `DATE()` and failed BIRD's exact-match; on q753 it missed the value `'No Colour'` (correction, Nov 14: BIRD's descriptions do not mention it either; only the
  generic profile shows it, so this pilot difference is noise or chance).
- **Repeat noise:** 16 of 135 question × arm × model cells had mixed outcomes across 3 repeats, so M3 keeps 2 evidence
  tracks but single repeats are not enough for per-question claims.
- **Composer** costs ~10–20× more per correct answer than Haiku/Luna and is 2–3× slower, with long tails.
- **ValuePulse context size:** ~10K tokens per database (not 38K; that included ValuePulse's private prompt and rules).

Defect found and fixed in ValuePulse during the pilot (not part of the benchmark's frozen inputs):
the YAML builder swapped `"` for `'`, turning quoted columns (`SUM("Enrollment (K-12)")`) into text literals, and the
table lookup missed tables whose view ID is a bare key, dropping their physical-column lists. After the fix, misquoted
columns in the 11 exports went from 105 to 0. C3 for M3 uses the fixed export (`contexts/valuepulse/`); the pilot's
original C3 files are kept in `contexts/valuepulse-v1/` with checksums in each record.

Suggested before M3: add C2 (generic profiling) back to the comparison; keep evidence on/off; consider C3 = C1 +
ValuePulse with value semantics (top values per column) as the primary ValuePulse arm, decided before any M3 call.

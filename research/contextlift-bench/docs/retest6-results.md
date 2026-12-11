# Re-test 6 results: structured column descriptions (Nov 16, 2026)

125 fresh questions (`final5`), Haiku 5.5 / GPT-6 Luna / Composer 2.5, evidence off, 1,500 calls, $4.26.

| Model | C1 BIRD | C2 BIRD + profile | C4w ValuePulse (sentences) | C4s ValuePulse (structured) |
|---|---|---|---|---|
| Haiku 5.5 | 53.6 | 55.2 | 48.8 | 50.4 |
| Composer 2.5 | 48.0 | 44.0 | 45.6 | 46.4 |
| GPT-6 Luna | 37.6 | 45.6 | 37.6 | 38.4 |
| Pooled | 46.4 | 48.3 | 44.0 | 45.1 |

Paired cluster bootstrap (databases): C4s − C4w **+1.1** [−1.9, +3.8]; C4s − C1 −1.3 [−5.8, +3.4]; C4s − C2 −3.2 [−7.5, +1.1].

**Verdict: null** against the pre-registered +2 points. Same direction for all three models. 67 Luna calls hit
OpenAI rate limits (spread evenly: 14–20 per arm) and count as wrong. Structured columns stay behind
`SemanticModelMapper.StructuredColumns` (off by default); certification (re-test 5, +4.8) remains the lever.

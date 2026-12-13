# Voice speed report

**Machine:** the owner's laptop, Apple silicon, no discrete GPU. **Measured:** 2026-12-12. The first table is the owner's session; the second table below was re-measured by the
build through the running sidecar.
**Sentence:** "Sure, I can help with that. Let me pull up your account real quick." Model files and Python
environments came from the prepared runtime folder; nothing was downloaded at run time.

The real-time factor (RTF) is seconds to generate per second of audio: below 1.0 is faster than speech. Time to first
audio is the same as the total time for Chatterbox and Qwen3-TTS (they are used without streaming); Kokoro reports its
first chunk separately in the `X-First-Audio-Ms` header of each request, so every real request carries its own number.

| Engine | Voice | Device | Time | Audio | Real-time factor | Time to first audio |
|---|---|---|---|---|---|---|
| Kokoro | af_heart (American) | CPU | 0.88 s | 4.1 s | 0.21 | about 0.9 s (a short line is one chunk) |
| Kokoro | bf_emma (British) | CPU | 0.94 s | 4.5 s | 0.21 | about 0.9 s |
| Chatterbox Turbo (with [laugh]) | default | Apple GPU (MPS), warm | 4.88 s | 4.2 s | 1.16 | 4.9 s (first ever call also loads the model: 33.3 s) |
| Qwen3-TTS 1.7B VoiceDesign | designed | CPU (MPS fails for this model) | 12.21 s | 4.1 s | 2.98 | 12.2 s |

A ~10-second status update is about 2.4 times the length of the test sentence, so expect roughly 2 s (Kokoro), 11 s
(Chatterbox Turbo) and 29 s (Qwen3-TTS) of generation. The "about 10 seconds" figure is an extrapolation from the
sentence above; the status update's own timing is shown in the app each time it is generated.

## Re-measured through the sidecar (2026-12-12, build session)

The same laptop, no GPU used by the build, real requests to `POST /speak` on the running sidecar
(`tools/voice.sh <worktree> start`), one cold call (model load) then one warm call each. Generation time and audio length
are the `X-Generation-Ms` and `X-Audio-Seconds` response headers. The Python runtime was started with the offline
environment (no network); weights checked with `setup.sh check` (all pinned files ok) before the run.

| Engine | Text | Call | Generation | Audio | Real-time factor |
|---|---|---|---|---|---|
| Kokoro, bf_emma | 3-sentence status update | cold | 7.70 s | 8.40 s | 0.92 |
| Kokoro, bf_emma | same | warm | 1.29 s | 8.40 s | 0.15 |
| Chatterbox Turbo, default voice | the test sentence | cold | 30.46 s | 4.00 s | 7.6 |
| Chatterbox Turbo, default voice | same | warm | 5.34 s | 3.72 s | 1.44 |
| Qwen3-TTS VoiceDesign (warm British woman) | same | cold | 54.66 s | 4.40 s | 12.4 |
| Qwen3-TTS VoiceDesign | same | warm | 18.48 s | 4.00 s | 4.6 |

Reading: Kokoro on CPU makes an 8-second status update in about 1.3 s once loaded. Chatterbox Turbo is about 1.4 times
slower than speech and Qwen3-TTS about 4.6 times slower, so a 10-second Qwen3-TTS line would take over 40 s, well past the
20-second fallback to Kokoro. These runs are single samples on a laptop that may have been busy with other work, so
treat them as order of magnitude; the owner's table above was measured on a quiet machine and is a bit faster for
Chatterbox and Qwen3-TTS.

## Measured in the app (2026-12-12, code commit dfd4a0f)

From the recorded journey, with the app and the recording running on the same laptop (two runs, one sidecar; the models
were already loaded in the second). The test sentence was played on the Voice preview page:

| Engine | First play, run 2 | Second play, run 2 | Audio |
|---|---|---|---|
| Kokoro (bf_emma, then af_heart: one play each) | 1.4 s | 1.0 s | 4.4 s / 4.0 s |
| Chatterbox Turbo, default voice | 12.5 s | 9.9 s | 4.1 s / 4.0 s |
| Qwen3-TTS, designed British voice | 17.2 s | 10.5 s | 3.6 s / 4.0 s |

The 12.3-second status update was requested twice per run with Chatterbox Turbo and twice with Qwen3-TTS saved as the
agent's engine. All eight requests passed the 20-second limit and Kokoro spoke the line. On this laptop under that load,
neither slower engine delivered a status update in time, so the 11-second Chatterbox estimate above did not hold.

## The 10-second status update, measured directly (2026-12-12)

Two faults in the Chatterbox path were found and fixed here: on the Apple GPU it failed outright ("Output channels >
65536 not supported") on any long line and on every reference-clip voice, so some of the 20-second fallbacks above were
in fact errors. Long lines are now spoken in short pieces, and a reference clip is read on the CPU.

Same laptop, `POST /speak` on the running sidecar, the 3-sentence status update used by the app:

| Engine | Call | Generation | Audio | Real-time factor | First piece ready |
|---|---|---|---|---|---|
| Kokoro, bf_emma | warm | 1.7 s | 11.5 s | 0.15 | 1.7 s |
| Chatterbox Turbo, default voice | first after start (loads the model) | 28.0 s | 11.2 s | 2.5 | 4.9 s after loading |
| Chatterbox Turbo, default voice | warm | 11.9 s | 11.3 s | 1.05 | 3.7 s |
| Qwen3-TTS VoiceDesign (warm British woman) | first after start | 40.4 s | 14.6 s | 2.8 | 35.0 s after loading |
| Qwen3-TTS VoiceDesign | warm | 28.3 s | 12.0 s | 2.4 | 28.3 s |

The audio is returned only when the whole line is done, so what a listener waits for is the Generation column. Warm
Chatterbox Turbo fits inside the 20-second limit on an otherwise quiet laptop; Qwen3-TTS does not, and Kokoro speaks
its status updates. With the app and a screen recording running on the same laptop, both Chatterbox Turbo status
updates (first and second request) still passed 20 s and were spoken by Kokoro, so do not count on it under load.

## Defaults chosen from these numbers

- Default for short lines: Kokoro (RTF 0.21, under a second for a sentence, runs on CPU).
- Chatterbox Turbo is for expressive lines and cloned voices; its RTF is above 1.0, so it is not the default.
- Qwen3-TTS is for designed voices only; RTF near 3.
- Slow-engine fallback to Kokoro: when an agent's line is spoken with Chatterbox Turbo or Qwen3-TTS and the engine is not
  finished within 20 seconds (`Voice:SlowEngineSeconds`), Kokoro speaks that line and the result says which engine spoke
  and why (`X-Voice-Fallback`). Previews and the comparison page wait for the chosen engine instead, so you can hear it.

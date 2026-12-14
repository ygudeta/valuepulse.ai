# Voices for agents

Every ValuePulse agent (an integration) can have its own voice. Voices are made on this deployment by the voice sidecar
(`backend/voice_api`); text never leaves it. Each engine's licence was read from its official model card on 2026-12-12.
No voice cloning of real people, and no non-commercial voice or model, is offered.

## Engines

| Engine | Licence | Source (model card) | Good for |
|---|---|---|---|
| Kokoro (Kokoro-82M) | Apache-2.0 | https://huggingface.co/hexgrad/Kokoro-82M | Default for short spoken lines; fixed voices; fast on a laptop CPU. No tags, no cloning, no voice design. |
| Chatterbox Turbo | MIT | https://huggingface.co/ResembleAI/chatterbox-turbo | Expressive lines with `[laugh]` and `[sigh]`; a zero-shot voice from a reference clip. |
| Qwen3-TTS (1.7B VoiceDesign) | Apache-2.0 | https://huggingface.co/Qwen/Qwen3-TTS-12Hz-1.7B-VoiceDesign | A voice designed from a description such as "warm, friendly woman in her 30s". Slow on CPU. |
| Orpheus | not enabled, licence unverified | https://huggingface.co/canopylabs/orpheus-3b-0.1-ft | Off. Gated, Llama-based weights; enabled only after an admin records the licence confirmation (`Voice:Orpheus:LicenceConfirmed`). No Orpheus weights are installed. |

## Voices offered

| Engine | Voice id | Accent | Gender | Licence |
|---|---|---|---|---|
| kokoro | af_heart | American | female | Apache-2.0 |
| kokoro | af_bella | American | female | Apache-2.0 |
| kokoro | am_michael | American | male | Apache-2.0 |
| kokoro | bf_emma | British | female | Apache-2.0 |
| kokoro | bf_isabella | British | female | Apache-2.0 |
| kokoro | bm_george | British | male | Apache-2.0 |
| kokoro | bm_lewis | British | male | Apache-2.0 |
| kokoro | af_nicole | American | female | Apache-2.0 |
| kokoro | af_sarah | American | female | Apache-2.0 |
| kokoro | af_aoede | American | female | Apache-2.0 |
| kokoro | af_kore | American | female | Apache-2.0 |
| kokoro | af_nova | American | female | Apache-2.0 |
| kokoro | af_alloy | American | female | Apache-2.0 |
| kokoro | af_sky | American | female | Apache-2.0 |
| kokoro | am_fenrir | American | male | Apache-2.0 |
| kokoro | am_puck | American | male | Apache-2.0 |
| kokoro | bm_fable | British | male | Apache-2.0 |
| chatterbox | default | American | neutral | MIT |
| chatterbox | reference | as the reference clip | as the clip | MIT (the clip needs the organisation's written right to use it) |
| qwen | designed-american | American (from the description) | female | Apache-2.0 |
| qwen | designed-british | British (from the description) | female | Apache-2.0 |
| qwen | designed-australian | Australian (from the description) | female | Apache-2.0 |
| qwen | designed-indian | Indian English (from the description) | female | Apache-2.0 |
| orpheus | tara, dan, emma, josh | American | mixed | not enabled, licence unverified |

Accents: Kokoro offers American and British English only. Australian and Indian English exist only as Qwen3-TTS designed
voices, where the accent comes from the description and its quality is not promised. Other Kokoro voices installed with the
model (other languages, and English voices graded below C on the model's voice list) are not offered.

## Emotion tags

Agents write one style: `[laugh]`, `[sigh]`, `[pause]`. `<laugh>` and `(laugh)` are read as the same tag. The service
writes each tag the way the engine wants it (Chatterbox `[laugh]`, Orpheus `<laugh>`); an engine that cannot voice a tag
has it removed, never spoken. `[pause]` becomes a short pause mark.

## Using it

- `POST /voice/speak` with `{ "text": "...", "agentId": 123 }` (the agent's saved voice) or `{ "text", "engine", "voice" }`.
  Returns `audio/wav`; headers `X-Voice-Engine`, `X-Generation-Ms`, `X-First-Audio-Ms`, `X-Audio-Seconds`, `X-AI-Voice: true`
  and, when a slow engine was replaced by Kokoro, `X-Voice-Fallback`. When the sidecar is down: `503` with a reason.
- Admins edit a voice on the agent's **Voice** tab (Access management > Agents > open the agent) and compare engines
  on **Voice preview** (Access management > Voice preview).
- Speech played on the Voice tab and Voice preview is labelled "AI voice". Agent speech in meetings and recordings is not
  built yet; it must carry the same label and caption when it is.
- Reference clips: an admin must tick that the organisation has the written right to use the recording; the clip stays on
  the deployment (in the sidecar's data folder). There is no way to name a real person to copy.

## Running it

`backend/voice_api/run.sh start` starts Kokoro and Qwen3-TTS on port 8765 and Chatterbox Turbo on 8766 (own Python
environment). `backend/voice_api/setup.sh` checks, pins or downloads the weights. The backend finds the sidecar at
`Voice:BaseUrl` (default `http://localhost:8765`). Speed: see [voice-speed-report.md](voice-speed-report.md).

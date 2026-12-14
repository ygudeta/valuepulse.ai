# Natural voices for agents in videos and meetings

## User need
Admins and everyday users want each ValuePulse agent (for example Atlas) to have its own natural, recognisable voice that sounds the same in recordings, meetings and previews, without any text leaving the deployment. An admin picks an engine, a voice (or describes one), an accent and a speed, hears it, and saves it. A user can generate a short spoken status update from the agent.

## Design decisions (owner choice of engines, 2026-12-11)
- **Self-hosted sidecar** (a local process like the other sidecars). No hosted demo pages or cloud TTS at runtime. No text leaves the deployment.
- **Pluggable engines** behind one interface:
  - **Kokoro** (hexgrad Kokoro-82M, reported Apache-2.0; the builder confirms on the official model card and records the result, or ships it disabled): small and fast on a laptop CPU. It is the **laptop default for short spoken lines** (status updates, meeting answers) and the **fallback when a heavier engine is slow**. Fixed voices only, with American and British English voices; no emotion tags, no cloning, no voice design. The owner chose it after trying the public Kokoro demo page (a demo only; never called at runtime).
  - **Chatterbox Turbo** (MIT): the engine for **expressive lines** with tags (`[laugh]`, `[sigh]`) and for **cloned (zero-shot) voices** from a short reference clip.
  - **Qwen3-TTS**: the engine for **designed voices**; streaming and "Voice Design" (voice from a description such as "warm, friendly woman in her 30s"). Reported Apache-2.0; the builder must confirm on the official model card before adding, and record the result. If it cannot be confirmed, the engine ships disabled.
  - **Orpheus** (voices tara, dan, emma, josh; tags `<laugh>`, `<sigh>`): optional, **off by default**, enabled only after its licence is confirmed (gated, Llama-based weights). The engine is built but not enabled; enabling needs a recorded licence confirmation in settings.
- **Which engine is the default is decided by measurement, not by this spec.** The builder runs the speed report (real-time factor and time to first audio, per engine) on this laptop. The default for short lines is the fastest engine that sounds natural there (expected: Kokoro). If a heavier engine's real-time factor is above 1.0 or its first audio is slower than the report's stated limit, the service falls back to Kokoro for that line and the result shows which engine spoke. The report names the machine and the chosen defaults.
- **Voice profile** per agent: engine, voice or description, accent, speed. Stored with the agent's account. Editable by admins only.
- **Emotion tags normalised**: agents write one style, `[laugh]`, `[sigh]`, `[pause]`; the service translates to each engine's form (for example `<laugh>` for Orpheus) and strips tags an engine cannot voice.
- **Fallback**: when the sidecar is down, the web app speaks with the browser's built-in speech and shows "Using browser voice". The API returns a clear 503 with a reason, never silence.
- **Setup downloads model weights** (pinned version and checksum); weights are never committed. Licences go into the third-party notices.
- **Hardware**: must run on a laptop CPU or Apple silicon without a GPU. The builder measures and reports real-time factor (seconds to generate per second of audio) and time to first audio for a ~10-second status update, per engine, on the machine used.
- **Safety**: no cloning of real people. A reference clip may only be a recording the organisation has a written right to use; the upload dialog states this and the clip stays inside the deployment. Every spoken agent line is labelled as AI-generated (caption and roster label).

## Journey
Main journey (admin, owner token):
1. Open the agent profile for **Atlas** (Settings > Agents > Atlas) and open the **Voice** tab.
2. See the preselected default engine (from the speed report, expected **Kokoro**); choose accent **British**, a voice, speed 1.0 (switch to **Chatterbox Turbo** to use tags or a cloned voice). Press **Preview**; the page plays the agent's own sample status line and shows the engine, time taken and length.
3. Press **Generate status update (10 s)**; the platform builds a short spoken status from the agent's latest real data (demo data on the slot) and plays it, with a download link and an "AI voice" label.
4. Press **Save voice**. Reopen the profile: the voice settings persist.
5. Open **Voice preview** (Settings > Voice preview): the same sentence ("Sure, I can help with that. Let me pull up your account real quick") plays across every enabled engine and voice (including a Kokoro British and a Kokoro American voice) in a comparison table with speed and size per row. Disabled engines show their reason (for example "Orpheus: licence not yet confirmed").
6. Stop the sidecar, press Preview again: the browser voice speaks and a notice says so.
7. As **Bea Business** (`--as 13`), open the same profile: voice is read-only; saving is refused.

## Acceptance criteria
Mirrors `.factory/acceptance.json` (A1 to A19). Setup script, third-party notices, Voice preview and speed report all include Kokoro (A7, A12, A13, A14, A19).

## How this beats the market
1. **The voice belongs to the agent.** Atlas sounds the same in every recording, meeting and preview, because the voice lives in its profile. Voice is set once, not per request.
2. **Preview with real content.** Preview and "Generate status update" read the agent's own output from the user's data, not a stock sample.
3. **Private by design.** Voices run on the deployment; text never leaves it. A docs page lists every voice, accent and licence in one place, and the comparison page plays one sentence across all engines.
4. **Honest and disclosed.** Every spoken agent line carries a visible "AI voice" label and caption, and the product says plainly which accents are available locally rather than faking one. (Owner decision 2026-12-13: in this ticket the label and caption are on the Voice tab's status update and the Voice preview page; agent speech in meetings and recordings arrives with W7, and labelling it there is a follow-up.)
5. **One tag style.** Agents write one set of emotion tags; the platform translates them for each engine, and unsupported tags are dropped instead of read aloud.
6. **Safe by default.** No cloning of real people; an engine with an unconfirmed licence stays off until an admin records the confirmation.

## Metric
- Share of agent-spoken lines in recordings and meetings produced by the sidecar (not the browser fallback): target above 95% when the sidecar is up.
- Median generation time for a 10-second status update on a CPU laptop, reported per engine (real-time factor).
- Number of agents with a saved voice profile.

## Out of scope
- Voice cloning of real people, and any non-commercial voice or model.
- The Piper engine (GPL-3.0 engine and many non-commercial voices).
- Kokoro emotion tags, cloning or voice design (Kokoro has fixed voices only).
- GPU-only engines or hosted TTS.
- Australian and Indian English as guaranteed accents: accent comes from the engine's voices or Voice Design description, and the docs list what each engine actually offers. Quality of those accents is not promised.
- Real-time two-way voice conversation; speech-to-text.
- Redesigning the agent profile beyond adding the Voice tab.

## Risk
Owner approval needed (rule 7):
- **Database migration**: new voice profile fields/table stored with the agent account.
- **Settings**: per-engine enable flags and licence confirmation.
- **Deployment/setup**: a new sidecar and a setup step that downloads model weights.
- **Access policy**: admin-only edit of voice profile.
- Third-party notices change (licences).

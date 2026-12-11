# ValuePulse-side runners (private: they call ValuePulse code)

Backend ground tests used for the study; they run inside ValuePulse's test host (`GroundTests.csproj` with project
references to the backend). Not part of the public release.

- `VpExportLive.cs`: exports each 360 product's semantic-model YAML exactly as the SQL generator builds it (C3/C4 input).
- `ModelSwapLive.cs`: points every generative AI component of company 2 at one model, runs the T3 research questions
  (research mode) and T4 board briefs on the BIRD products, records every AI call, then restores the overrides exactly.
- `run_t3t4.sh`: runs ModelSwapLive for Haiku 5.5, GPT-6 Luna and Composer 2.5 (Composer through `vpbench bridge --port 1234`,
  registered as ValuePulse's LM Studio provider).

#!/usr/bin/env bash
# Run the sidecar tests, including the network-blocked real-engine test (A11), and save the output as evidence.
#   bash backend/voice_api/test.sh
# Uses TTS_RUNTIME (default ~/Documents/valuepulse/tts-runtime). Offline; exits non-zero if any test fails, and the
# real-engine test fails rather than skips when the model files are missing.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$HERE/../.." && pwd)"
RT="${TTS_RUNTIME:-$HOME/Documents/valuepulse/tts-runtime}"
OUT="$ROOT/.factory/evidence/a11"; mkdir -p "$OUT"
LOG="$OUT/sidecar-tests.txt"
export VOICE_MODELS_DIR="$RT/models" HF_HOME="$RT/hf-cache" HF_HUB_OFFLINE=1 VOICE_REQUIRE_MODELS=1 VOICE_ENGINES=kokoro
unset VOICE_PEER_URL
dirty="$(git -C "$ROOT" status --porcelain -- backend | head -1)"
{
  echo "commit: $(git -C "$ROOT" rev-parse --short HEAD)${dirty:+ (with uncommitted backend changes)}"
  echo "date:   $(date -u +%Y-%m-%dT%H:%M:%SZ)"
} > "$LOG"
rc=0
# the home folder is replaced with ~ so that no user name ends up in the evidence
"$RT/.venv/bin/python" -I -B -m unittest discover -s "$HERE/tests" -t "$HERE" -v 2>&1 | sed "s|$HOME|~|g" | tee -a "$LOG" || rc=$?
echo "exit: $rc" | tee -a "$LOG"
exit "$rc"

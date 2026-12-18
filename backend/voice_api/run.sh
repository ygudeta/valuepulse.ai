#!/usr/bin/env bash
# Start the voice sidecar on this machine (no GPU needed).
#   backend/voice_api/run.sh [start|stop|status]
# Runtime folder (Python environments + model weights, never committed): TTS_RUNTIME, default
# ~/Documents/valuepulse/tts-runtime. Create it with setup.sh. Two processes: Kokoro and Qwen3-TTS on :8765, and
# Chatterbox Turbo on :8766 (it needs a newer transformers, so it lives in its own environment).
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
RT="${TTS_RUNTIME:-$HOME/Documents/valuepulse/tts-runtime}"
RUN="${VOICE_RUN_DIR:-$HERE/.run}"; mkdir -p "$RUN"
ACTION="${1:-start}"
stop() { for p in main chatterbox; do [ -f "$RUN/$p.pid" ] && kill "$(cat "$RUN/$p.pid")" 2>/dev/null || true; rm -f "$RUN/$p.pid"; done; }
case "$ACTION" in
  stop) stop; echo "voice sidecar stopped"; exit 0 ;;
  status) curl -s http://127.0.0.1:8765/health || { echo "voice sidecar is not running"; exit 1; }; exit 0 ;;
esac
stop
export VOICE_MODELS_DIR="$RT/models" VOICE_DATA_DIR="$RUN/data" HF_HOME="$RT/hf-cache" HF_HUB_OFFLINE=1 PYTHONDONTWRITEBYTECODE=1
cd "$HERE"
VOICE_ENGINES=chatterbox nohup "$RT/.venv-chatterbox/bin/python" -m uvicorn main:app --host 127.0.0.1 --port 8766 > "$RUN/chatterbox.log" 2>&1 &
echo $! > "$RUN/chatterbox.pid"
VOICE_ENGINES=kokoro,qwen VOICE_PEER_URL=http://127.0.0.1:8766 nohup "$RT/.venv/bin/python" -m uvicorn main:app --host 127.0.0.1 --port 8765 > "$RUN/main.log" 2>&1 &
echo $! > "$RUN/main.pid"
for _ in $(seq 1 30); do curl -s -o /dev/null http://127.0.0.1:8765/health && { echo "voice sidecar up on http://127.0.0.1:8765"; exit 0; }; sleep 1; done
echo "voice sidecar did not start; see $RUN/main.log" >&2; exit 1

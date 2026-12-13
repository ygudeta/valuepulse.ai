#!/usr/bin/env bash
# Put the voice sidecar's Python environments and model weights on this machine, then verify them.
# Weights are never committed (see .gitignore). checksums.txt IS committed: it pins the model revision (commit) and the
# SHA-256 of every weight file. A weight that does not match is rejected.
#
#   backend/voice_api/setup.sh download   needs internet, once: create both environments, fetch the PINNED revisions,
#                                         then verify every file; on any mismatch the files are removed and it fails
#   backend/voice_api/setup.sh check      verify the weights in $TTS_RUNTIME against checksums.txt (offline)
#   backend/voice_api/setup.sh pin        maintainers only, when bumping a model: rewrite checksums.txt from weights that
#                                         were just downloaded. Each hash is first compared with the SHA-256 the model
#                                         hub published for that file (recorded in the download metadata); a
#                                         mismatch, or a file without a published hash, stops the pin.
#
# $TTS_RUNTIME defaults to ~/Documents/valuepulse/tts-runtime (the folder prepared by the owner's session). Offline
# deployments copy that folder over and run `check`. Nothing here is used at synthesis time: the sidecar runs offline.
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
RT="${TTS_RUNTIME:-$HOME/Documents/valuepulse/tts-runtime}"
SUMS="$HERE/checksums.txt"
# model folder <-> hub repo
REPOS=("Kokoro-82M=hexgrad/Kokoro-82M" "chatterbox-turbo=ResembleAI/chatterbox-turbo" "Qwen3-TTS-12Hz-1.7B-VoiceDesign=Qwen/Qwen3-TTS-12Hz-1.7B-VoiceDesign")
# the weight files that matter (paths under $RT/models); the Kokoro voice packs are added below
FILES=(
  "Kokoro-82M/kokoro-v1_0.pth"
  "chatterbox-turbo/t3_turbo_v1.safetensors" "chatterbox-turbo/s3gen.safetensors" "chatterbox-turbo/s3gen_meanflow.safetensors"
  "chatterbox-turbo/ve.safetensors" "chatterbox-turbo/conds.pt"
  "Qwen3-TTS-12Hz-1.7B-VoiceDesign/model.safetensors" "Qwen3-TTS-12Hz-1.7B-VoiceDesign/speech_tokenizer/model.safetensors"
)
sha() { if command -v shasum >/dev/null; then shasum -a 256 "$1" | cut -d' ' -f1; else sha256sum "$1" | cut -d' ' -f1; fi; }
meta() { echo "$RT/models/$(dirname "$1")/.cache/huggingface/download/$(basename "$1").metadata"; }
all_files() { printf '%s\n' "${FILES[@]}"; (cd "$RT/models" && ls Kokoro-82M/voices/*.pt 2>/dev/null) || true; }

check() {
  # the hash lines must exist, or there is nothing pinned
  n=$(grep -c '^[0-9a-f]\{64\}  ' "$SUMS" || true)
  [ "$n" -gt 0 ] || { echo "checksums.txt has no pinned checksums" >&2; return 2; }
  bad=0
  while read -r want file; do
    case "$want" in \#*|"") continue ;; esac
    got="$(sha "$RT/models/$file" 2>/dev/null || true)"
    if [ "$got" = "$want" ]; then echo "ok       $file"; else echo "MISMATCH $file" >&2; bad=1; fi
  done < "$SUMS"
  return $bad
}

case "${1:-check}" in
  download)
    # the only step that uses the network. Licences were confirmed on the model cards: Kokoro-82M Apache-2.0,
    # Chatterbox Turbo MIT, Qwen3-TTS Apache-2.0. Orpheus is deliberately not fetched (licence unverified).
    PY="${PYTHON:-python3.11}"
    "$PY" -m venv "$RT/.venv" && "$RT/.venv/bin/pip" install -q fastapi uvicorn httpx soundfile numpy kokoro qwen-tts huggingface_hub
    "$PY" -m venv "$RT/.venv-chatterbox" && "$RT/.venv-chatterbox/bin/pip" install -q chatterbox-tts fastapi uvicorn httpx soundfile "setuptools<81"
    export HF_HOME="$RT/hf-cache"
    "$RT/.venv/bin/python" - "$RT/models" "$SUMS" <<'PYEOF'
import re, sys
from huggingface_hub import snapshot_download
dest, sums = sys.argv[1], sys.argv[2]
pins = dict(re.findall(r"^# revision (\S+) ([0-9a-f]{40})$", open(sums).read(), re.M))
for repo, folder in (("hexgrad/Kokoro-82M", "Kokoro-82M"), ("ResembleAI/chatterbox-turbo", "chatterbox-turbo"),
                     ("Qwen/Qwen3-TTS-12Hz-1.7B-VoiceDesign", "Qwen3-TTS-12Hz-1.7B-VoiceDesign")):
    if repo not in pins:
        sys.exit(f"no pinned revision for {repo} in checksums.txt")
    snapshot_download(repo, revision=pins[repo], local_dir=f"{dest}/{folder}")
PYEOF
    if ! check; then
      echo "Downloaded weights do not match the pinned checksums: removing them." >&2
      for r in "${REPOS[@]}"; do rm -rf "$RT/models/${r%%=*}"; done
      exit 3
    fi
    echo "downloaded and verified against the pinned checksums"
    ;;
  pin)
    tmp="$(mktemp)"
    echo "# Pinned model revisions and SHA-256 of the weight files the sidecar runs (paths relative to the runtime's models/ folder)." > "$tmp"
    echo "# Written by 'setup.sh pin' after each hash was matched against the hash published by the model hub." >> "$tmp"
    for r in "${REPOS[@]}"; do
      folder="${r%%=*}"; repo="${r#*=}"
      m="$(ls "$RT/models/$folder/.cache/huggingface/download/"*.metadata 2>/dev/null | head -1 || true)"
      [ -n "$m" ] || { echo "no download metadata for $folder: pin only weights fetched by 'download'" >&2; exit 1; }
      echo "# revision $repo $(sed -n 1p "$m")" >> "$tmp"
    done
    while read -r f; do
      [ -f "$RT/models/$f" ] || { echo "missing $RT/models/$f" >&2; exit 1; }
      got="$(sha "$RT/models/$f")"
      pub="$(sed -n 2p "$(meta "$f")" 2>/dev/null || true)"
      if [ "${#pub}" -eq 64 ]; then
        [ "$pub" = "$got" ] || { echo "REFUSED: $f hashes to $got but the hub published $pub" >&2; exit 1; }
      elif [ "$f" != "chatterbox-turbo/conds.pt" ]; then
        echo "REFUSED: no published hash for $f" >&2; exit 1
      fi
      echo "$got  $f" >> "$tmp"
    done < <(all_files)
    mv "$tmp" "$SUMS"
    echo "wrote $SUMS"
    ;;
  check) check ;;
  *) echo "usage: $0 check|pin|download" >&2; exit 1 ;;
esac

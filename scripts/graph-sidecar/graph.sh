#!/usr/bin/env bash
# The optional governance graph sidecar (Oxigraph), on localhost only.
#   graph.sh checksum   download the pinned release and print its SHA-256 (to compare with the release page and pin)
#   graph.sh setup      download the pinned release and install it only if it matches the pinned SHA-256
#   graph.sh start | stop | status
# ValuePulse finds it at http://127.0.0.1:7878 (override: VALUEPULSE_GRAPH_URL). Licence: see README.md here.
set -euo pipefail

VERSION="0.4.11"
HERE="$(cd "$(dirname "$0")" && pwd)"
HOME_DIR="${VALUEPULSE_GRAPH_HOME:-$HOME/.valuepulse/graph}"
PORT="${VALUEPULSE_GRAPH_PORT:-7878}"
BIN="$HOME_DIR/oxigraph-$VERSION"

case "$(uname -s)-$(uname -m)" in
  Darwin-arm64) PLATFORM="aarch64_apple" ;;
  Darwin-x86_64) PLATFORM="x86_64_apple" ;;
  Linux-x86_64) PLATFORM="x86_64_linux_gnu" ;;
  Linux-aarch64) PLATFORM="aarch64_linux_gnu" ;;
  *) echo "No Oxigraph release for this platform." >&2; exit 1 ;;
esac
ASSET="oxigraph_v${VERSION}_${PLATFORM}"
URL="https://github.com/oxigraph/oxigraph/releases/download/v${VERSION}/${ASSET}"

sha() { if command -v sha256sum >/dev/null; then sha256sum "$1" | cut -d' ' -f1; else shasum -a 256 "$1" | cut -d' ' -f1; fi; }

download() { mkdir -p "$HOME_DIR"; curl --fail --location --proto '=https' --silent --show-error -o "$1" "$URL"; }

case "${1:-}" in
  checksum)
    tmp="$(mktemp)"; download "$tmp"; echo "$(sha "$tmp")  $ASSET"; rm -f "$tmp" ;;
  setup)
    want="$(awk -v a="$ASSET" '$2 == a { print $1 }' "$HERE/checksums.sha256")"
    if [ -z "$want" ]; then
      echo "No pinned checksum for $ASSET in checksums.sha256. Run 'graph.sh checksum', compare it with the release page, add the line, then run setup again." >&2
      exit 1
    fi
    tmp="$(mktemp)"; download "$tmp"
    got="$(sha "$tmp")"
    if [ "$got" != "$want" ]; then rm -f "$tmp"; echo "Checksum mismatch for $ASSET: expected $want, got $got. Nothing installed." >&2; exit 1; fi
    mv "$tmp" "$BIN"; chmod 755 "$BIN"; echo "Installed Oxigraph $VERSION at $BIN" ;;
  start)
    [ -x "$BIN" ] || { echo "Not installed. Run: $0 setup" >&2; exit 1; }
    mkdir -p "$HOME_DIR/data"
    nohup "$BIN" serve --location "$HOME_DIR/data" --bind "127.0.0.1:$PORT" >"$HOME_DIR/graph.log" 2>&1 &
    echo $! >"$HOME_DIR/graph.pid"; echo "Graph sidecar starting on http://127.0.0.1:$PORT" ;;
  stop)
    if [ -f "$HOME_DIR/graph.pid" ]; then kill "$(cat "$HOME_DIR/graph.pid")" 2>/dev/null || true; rm -f "$HOME_DIR/graph.pid"; fi
    echo "Graph sidecar stopped." ;;
  status)
    if curl --fail --silent --max-time 2 "http://127.0.0.1:$PORT/query?query=ASK%7B%7D" >/dev/null; then echo "up"; else echo "down"; exit 1; fi ;;
  *) echo "Usage: $0 checksum|setup|start|stop|status" >&2; exit 2 ;;
esac

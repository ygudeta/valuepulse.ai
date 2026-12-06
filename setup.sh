#!/usr/bin/env bash
# ValuePulse in Docker, one command: ./setup.sh   (options: ./setup.sh help; details in deploy/setup.sh)
exec "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/deploy/setup.sh" "$@"

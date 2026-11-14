#!/bin/zsh
# ContextLift T3/T4 inside ValuePulse (C3): one model at a time, 10 tasks x 3 repeats
G=/private/tmp/claude-501/-Users-yared-gudetavaluepulse-ai-Documents-valuepulse/9255de28-51ac-478a-be17-a5f7387afa24/scratchpad/groundtests
B=$HOME/Documents/valuepulse.ai-repo/research/contextlift-bench
cd $HOME/Documents/valuepulse/local-dev
set -a; eval "$(grep '^export' run-backend.sh | sed 's/^export //')"; . ./.env.anthropic; . ./.env.openai; set +a
HERE=$PWD; . ./dev-env.sh; export PATH="$HOME/.dotnet:$PATH" DOTNET_ROOT=$HOME/.dotnet
cd $G
for spec in bkx4e4x0gr:claude-haiku-5-5 wfrdzzmkiy:gpt-6-luna lms2lcl9dv:composer-2.5; do
  p=${spec%%:*}; m=${spec#*:}
  echo "$(date) start $m"
  SWAP_OUT=$B/runs/t3t4-vp-$m SWAP_PROVIDER=$p SWAP_MODEL=$m SWAP_REPEATS=3 SWAP_TASKS=$B/tasks/valuepulse_tasks.json \
    dotnet test --filter "FullyQualifiedName~ModelSwapLive" --no-build 2>&1 | grep -E "Passed!|Failed!|Error Message" -A2
  echo "$(date) done $m"
done

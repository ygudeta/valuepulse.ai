#!/bin/zsh
# ContextLift research variants (legacy vs certified planner catalog), Haiku and Luna, R1-R6 x 2 repeats;
# one process per task and repeat, killed after 25 min (recorded as a hang);
# company 2's AI model overrides are restored from the original snapshot after every task.
G=/private/tmp/claude-501/-Users-yared-gudetavaluepulse-ai-Documents-valuepulse/9255de28-51ac-478a-be17-a5f7387afa24/scratchpad/groundtests
B=$HOME/Documents/valuepulse.ai-repo/research/contextlift-bench
ORIG=$B/runs/original-overrides.json
LIMIT=1500
cd $HOME/Documents/valuepulse/local-dev
set -a; eval "$(grep '^export' run-backend.sh | sed 's/^export //')"; . ./.env.anthropic; . ./.env.openai; set +a
HERE=$PWD; . ./dev-env.sh; export PATH="$HOME/.dotnet:$PATH" DOTNET_ROOT=$HOME/.dotnet
cd $G
TASKS=(R1 R2 R3 R4 R5 R6)
for spec in bkx4e4x0gr:claude-haiku-5-5 wfrdzzmkiy:gpt-6-luna; do for VARIANT in legacy certified; do
  p=${spec%%:*}; m=${spec#*:}; OUT=$B/runs/t3t4-vp-$VARIANT-$m; mkdir -p $OUT
  echo "$(date) start $m"
  for rep in 0 1; do for t in $TASKS; do
    [ -f $OUT/$t-r$rep.json ] && continue
    start=$(date +%s)
    SWAP_VARIANT=$VARIANT SWAP_OUT=$OUT SWAP_PROVIDER=$p SWAP_MODEL=$m SWAP_REPEATS=3 SWAP_REPEAT_INDEX=$rep SWAP_ONLY=$t SWAP_RESTORE_FROM=$ORIG \
      SWAP_TASKS=$B/tasks/valuepulse_tasks.json dotnet test --filter "FullyQualifiedName~ModelSwapLive" --no-build > /dev/null 2>&1 &
    pid=$!
    # the test host can linger after the task: stop it once the result and the override restore are written
    while kill -0 $pid 2>/dev/null; do
      if [ -f $OUT/$t-r$rep.json ] && tail -1 $OUT/_log.txt | grep -q "restored overrides"; then sleep 2; pkill -f "GroundTests.dll"; kill $pid 2>/dev/null; break; fi
      [ $(( $(date +%s) - start )) -ge $LIMIT ] && { kill $pid 2>/dev/null; pkill -f "GroundTests.dll"; break; }
      sleep 5
    done
    wait $pid 2>/dev/null; code=$?
    if [ ! -f $OUT/$t-r$rep.json ]; then
      pkill -f "GroundTests.dll" 2>/dev/null
      echo "{\"id\":\"$t\",\"repeat\":$rep,\"model\":\"$m\",\"providerId\":\"$p\",\"seconds\":$(( $(date +%s) - start )),\"error\":\"hang: killed after ${LIMIT}s (exit $code)\",\"calls\":[],\"result\":null,\"kind\":\"$([ ${t:0:1} = R ] && echo research || echo board)\"}" > $OUT/$t-r$rep.json
      RESTORE_OUT=$OUT/_restore.log RESTORE_OVERRIDES=$ORIG dotnet test --filter "FullyQualifiedName~RestoreLive" --no-build > /dev/null 2>&1
      echo "$(date) $m $t r$rep HANG (killed), overrides restored" >> $OUT/_log.txt
    fi
  done; done
  echo "$(date) done $m $VARIANT"
done; done

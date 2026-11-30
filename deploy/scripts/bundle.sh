#!/usr/bin/env bash
# bundle.sh: deploy/.out/bundle.tar.gz = the repository's committed HEAD (backend, frontend, deploy) +
# the database migrations as one idempotent SQL script + the CollabIQ configuration. No secrets: those travel
# separately (make-env.sh) and only to the VM.
. "$(dirname "$0")/common.sh"
B="$OUT/bundle"; rm -rf "$B"; mkdir -p "$B"
git -C "$REPO" diff --quiet HEAD -- backend frontend deploy || warn "the repository has uncommitted changes in backend/frontend/deploy; the bundle uses the last commit"
say "Repository $(git -C "$REPO" log -1 --format='%h %s' | cut -c1-70)"
git -C "$REPO" archive --format=tar HEAD backend frontend deploy | tar -x -C "$B"
say "Database migrations → migrations.sql (idempotent)"
( cd "$WS/ValuePulse.Backend-master/ValuePulse.Backend" && . "$LD/dev-env.sh" >/dev/null 2>&1 && eval "$(grep '^export' "$LD/run-backend.sh")" \
  && dotnet ef migrations script --idempotent --no-build -o "$B/deploy/remote/migrations.sql" >/dev/null )
say "CollabIQ configuration"
set -a; . "$LD/collab/.env"; set +a
mkdir -p "$B/deploy/collab"
for x in certs jitsi mail-config radicale-config radicale-data webmail-ssl.php; do cp -R "$COLLAB_DATA/$x" "$B/deploy/collab/"; done
tar -C "$B" -czf "$OUT/bundle.tar.gz" .
rm -rf "$B"; chmod 600 "$OUT/bundle.tar.gz"
say "Bundle: $(du -h "$OUT/bundle.tar.gz" | cut -f1)"

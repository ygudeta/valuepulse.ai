#!/usr/bin/env bash
# bundle.sh: what the VM needs besides the code.
#   deploy/.out/extras.tar.gz  = the database migrations as one idempotent SQL script + the CollabIQ configuration
#   deploy/.out/commit         = the repository commit to deploy (the VM fetches it from GitHub with a read-only
#                                deploy key, so the code isn't uploaded from this computer)
# No secrets in either: those travel separately (make-env.sh) and only to the VM.
. "$(dirname "$0")/common.sh"
B="$OUT/bundle"; rm -rf "$B"; mkdir -p "$B/deploy/remote"
git -C "$REPO" diff --quiet HEAD -- backend frontend deploy guide || warn "the repository has uncommitted changes in backend/frontend/deploy/guide; the VM builds the last commit"
sha="$(git -C "$REPO" rev-parse HEAD)"
git -C "$REPO" fetch -q origin 2>/dev/null || true
git -C "$REPO" branch -r --contains "$sha" 2>/dev/null | grep -q . || die "commit ${sha:0:7} isn't on GitHub yet: push it first (the VM fetches it from there)"
echo "$sha" > "$OUT/commit"
say "Repository $(git -C "$REPO" log -1 --format='%h %s' | cut -c1-70)"
say "Database migrations → migrations.sql (idempotent)"
( cd "$WS/ValuePulse.Backend-master/ValuePulse.Backend" && . "$LD/dev-env.sh" >/dev/null 2>&1 && eval "$(grep '^export' "$LD/run-backend.sh")" \
  && dotnet ef migrations script --idempotent --no-build -o "$B/deploy/remote/migrations.sql" >/dev/null )
say "CollabIQ configuration"
set -a; . "$LD/collab/.env"; set +a
mkdir -p "$B/deploy/collab"
for x in certs jitsi mail-config radicale-config radicale-data webmail-ssl.php; do cp -R "$COLLAB_DATA/$x" "$B/deploy/collab/"; done
# WorkIQ editors (Word/Grid/Deck/PDF craft): built bundles stay out of git; ship them so the web image serves them
if [ -d "$WS/web-spa-client-prod/public/workiq" ]; then
  say "WorkIQ editors → frontend/public/workiq ($(du -sh "$WS/web-spa-client-prod/public/workiq" | cut -f1))"
  mkdir -p "$B/frontend/public"
  cp -R "$WS/web-spa-client-prod/public/workiq" "$B/frontend/public/"
else
  warn "no WorkIQ editor bundles in web-spa-client-prod/public/workiq: documents, sheets and decks won't open"
fi
tar -C "$B" -czf "$OUT/extras.tar.gz" .
rm -rf "$B"; chmod 600 "$OUT/extras.tar.gz"
say "Extras: $(du -h "$OUT/extras.tar.gz" | cut -f1) (code: GitHub ${sha:0:7})"

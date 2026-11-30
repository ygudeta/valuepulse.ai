#!/usr/bin/env bash
# dns.sh set <name> <ip>   → A records <name>.valuepulse.ai and *.<name>.valuepulse.ai, then wait until they resolve
# dns.sh delete <name>     → remove both
# GoDaddy API key in local-dev/secrets/godaddy.env (GODADDY_KEY=…, GODADDY_SECRET=…). Without it, or when GoDaddy
# refuses API access (accounts under 10 domains), the records to add by hand are printed and the script waits.
. "$(dirname "$0")/common.sh"
ACTION="$1"; NAME="$2"; IP="${3:-}"
API="https://api.godaddy.com/v1/domains/$ROOT_DOMAIN/records"
auth=""
if [ -f "$LD/secrets/godaddy.env" ]; then set -a; . "$LD/secrets/godaddy.env"; set +a; auth="sso-key $GODADDY_KEY:$GODADDY_SECRET"; fi
godaddy() { # method, record name, [body] → HTTP status
  curl -sS -o /tmp/vp-dns.$$ -w '%{http_code}' -X "$1" -H "Authorization: $auth" -H 'Content-Type: application/json' "$API/A/$2" ${3:+-d "$3"}
}
resolves() { # name ip → true when public DNS answers ip
  local got; got="$(dig +short "$1" @1.1.1.1 2>/dev/null | tail -1)"; [ "$got" = "$2" ]
}
case "$ACTION" in
  set)
    manual=1
    if [ -n "$auth" ]; then
      a="$(godaddy PUT "$NAME" "[{\"data\":\"$IP\",\"ttl\":600}]")"; b="$(godaddy PUT "*.$NAME" "[{\"data\":\"$IP\",\"ttl\":600}]")"
      c="$(curl -sS -o /tmp/vp-dns.$$ -w '%{http_code}' -X PUT -H "Authorization: $auth" -H 'Content-Type: application/json' "$API/MX/collabiq.$NAME" -d "[{\"data\":\"mail.$NAME.$ROOT_DOMAIN\",\"priority\":10,\"ttl\":600}]")"
      if [ "$a" = 200 ] && [ "$b" = 200 ] && [ "$c" = 200 ]; then manual=0; say "GoDaddy: $NAME.$ROOT_DOMAIN, *.$NAME.$ROOT_DOMAIN → $IP; MX collabiq.$NAME → mail.$NAME.$ROOT_DOMAIN"
      else warn "GoDaddy API refused ($a/$b): $(head -c 200 /tmp/vp-dns.$$)"; fi
    fi
    if [ $manual = 1 ]; then
      cat <<MSG

  Add these two records in GoDaddy → My Products → valuepulse.ai → DNS → Add New Record:
     Type A   Name $NAME      Value $IP   TTL 600 seconds
     Type A   Name *.$NAME    Value $IP   TTL 600 seconds
     Type MX  Name collabiq.$NAME   Value mail.$NAME.$ROOT_DOMAIN   Priority 10   TTL 600 seconds
  Waiting until they resolve (checks every 20 s; Ctrl-C to stop — re-run the same command later).

MSG
    fi
    for i in $(seq 1 180); do
      if resolves "$NAME.$ROOT_DOMAIN" "$IP" && resolves "meet.$NAME.$ROOT_DOMAIN" "$IP"; then say "DNS resolves: $NAME.$ROOT_DOMAIN → $IP"; exit 0; fi
      sleep 20
    done
    die "DNS still doesn't resolve to $IP after an hour"
    ;;
  delete)
    if [ -n "$auth" ]; then
      for n in "$NAME" "*.$NAME"; do s="$(godaddy DELETE "$n")"; [ "$s" = 204 ] && say "GoDaddy: removed $n" || warn "GoDaddy: $n not removed ($s)"; done
      s="$(curl -sS -o /dev/null -w '%{http_code}' -X DELETE -H "Authorization: $auth" "$API/MX/collabiq.$NAME")"; [ "$s" = 204 ] && say "GoDaddy: removed MX collabiq.$NAME" || warn "GoDaddy: MX collabiq.$NAME not removed ($s)"
    else
      say "Remove the A records '$NAME' and '*.$NAME' and the MX record 'collabiq.$NAME' in GoDaddy → valuepulse.ai → DNS"
    fi
    ;;
  *) die "usage: dns.sh set <name> <ip> | delete <name>";;
esac
rm -f /tmp/vp-dns.$$

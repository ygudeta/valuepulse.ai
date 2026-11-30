#!/usr/bin/env bash
# dns.sh set <name> <ip>   → A records <name>.valuepulse.ai and meet./mail./trino./spark./airflow.<name> (GoDaddy has no
#                             wildcards below the top level), MX collabiq.<name> → mail.<name>; then wait until they resolve
# dns.sh delete <name>     → remove them
# GoDaddy API key in local-dev/secrets/godaddy.env (GODADDY_KEY=…, GODADDY_SECRET=…). Without it, or when GoDaddy
# refuses API access (accounts under 10 domains), the records to add by hand are printed and the script waits.
. "$(dirname "$0")/common.sh"
ACTION="$1"; NAME="$2"; IP="${3:-}"
API="https://api.godaddy.com/v1/domains/$ROOT_DOMAIN/records"
SUBS="meet mail trino spark airflow"   # the services Caddy serves on <sub>.<name>.valuepulse.ai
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
      a="$(godaddy PUT "$NAME" "[{\"data\":\"$IP\",\"ttl\":1800}]")"; b=200
      for sub in $SUBS; do r="$(godaddy PUT "$sub.$NAME" "[{\"data\":\"$IP\",\"ttl\":1800}]")"; [ "$r" = 200 ] || b="$r"; done
      c="$(curl -sS -o /tmp/vp-dns.$$ -w '%{http_code}' -X PUT -H "Authorization: $auth" -H 'Content-Type: application/json' "$API/MX/collabiq.$NAME" -d "[{\"data\":\"mail.$NAME.$ROOT_DOMAIN\",\"priority\":10,\"ttl\":1800}]")"
      if [ "$a" = 200 ] && [ "$b" = 200 ] && [ "$c" = 200 ]; then manual=0; say "GoDaddy: $NAME and $(echo $SUBS | sed "s/ /, /g").$NAME → $IP; MX collabiq.$NAME → mail.$NAME.$ROOT_DOMAIN"
      else warn "GoDaddy API refused ($a/$b): $(head -c 200 /tmp/vp-dns.$$)"; fi
    fi
    if [ $manual = 1 ]; then
      cat <<MSG

  Add these records in GoDaddy → My Products → valuepulse.ai → DNS → Add New Record (TTL 1/2 hour):
     Type A   Name $NAME   Value $IP
$(for sub in $SUBS; do printf '     Type A   Name %s   Value %s\n' "$sub.$NAME" "$IP"; done)
     Type MX  Name collabiq.$NAME   Value mail.$NAME.$ROOT_DOMAIN   Priority 10
  (GoDaddy doesn't accept a wildcard such as *.$NAME.) Waiting until they resolve (checks every 20 s).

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
      for n in "$NAME" $(for sub in $SUBS; do echo "$sub.$NAME"; done); do s="$(godaddy DELETE "$n")"; [ "$s" = 204 ] && say "GoDaddy: removed $n" || warn "GoDaddy: $n not removed ($s)"; done
      s="$(curl -sS -o /dev/null -w '%{http_code}' -X DELETE -H "Authorization: $auth" "$API/MX/collabiq.$NAME")"; [ "$s" = 204 ] && say "GoDaddy: removed MX collabiq.$NAME" || warn "GoDaddy: MX collabiq.$NAME not removed ($s)"
    else
      say "Remove in GoDaddy → valuepulse.ai → DNS: A records $NAME, $(for sub in $SUBS; do printf '%s ' "$sub.$NAME"; done)and MX collabiq.$NAME"
    fi
    ;;
  *) die "usage: dns.sh set <name> <ip> | delete <name>";;
esac
rm -f /tmp/vp-dns.$$

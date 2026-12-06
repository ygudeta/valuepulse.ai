#!/usr/bin/env bash
# dns.sh set <domain> <ip>   DNS records for one environment, then wait until they resolve:
#                              A <domain>, A meet|mail|trino|spark|airflow.<domain> → ip, MX collabiq.<domain> → mail.<domain>
# dns.sh delete <domain>     remove them (GoDaddy) or say which to remove
# Any DNS provider works: without API access the records to add are printed and the script waits for them (DNS_WAIT=0:
# print only). Automatic with GoDaddy when GODADDY_KEY and GODADDY_SECRET are set (environment, deploy/.out/cloud.env,
# or the file named by GODADDY_ENV) and ROOT_DOMAIN is the GoDaddy domain that <domain> is under.
. "$(dirname "$0")/common.sh"
ACTION="${1:-}"; DOMAIN_NAME="${2:-}"; IP="${3:-}"
[ -n "$DOMAIN_NAME" ] || die "usage: dns.sh set <domain> <ip> | delete <domain>"
SUBS="meet mail trino spark airflow"   # what Caddy serves on <sub>.<domain> (Let's Encrypt needs one A record each)
DNS_WAIT="${DNS_WAIT:-1}"; [ "${DRY_RUN:-0}" = 1 ] && DNS_WAIT=0
if [ -n "${GODADDY_ENV:-}" ] && [ -f "$GODADDY_ENV" ]; then set -a; . "$GODADDY_ENV"; set +a; fi
auth=""; NAME=""
if [ -n "${GODADDY_KEY:-}" ] && [ -n "${GODADDY_SECRET:-}" ] && [ -n "$ROOT_DOMAIN" ] && [[ "$DOMAIN_NAME" == *".$ROOT_DOMAIN" ]]; then
  auth="sso-key $GODADDY_KEY:$GODADDY_SECRET"; NAME="${DOMAIN_NAME%.$ROOT_DOMAIN}"
fi
[ "${DRY_RUN:-0}" = 1 ] && auth=""
API="https://api.godaddy.com/v1/domains/$ROOT_DOMAIN/records"
TMP="$(mktemp)"; trap 'rm -f "$TMP"' EXIT
godaddy() { # method, type, relative name, [body] → HTTP status
  curl -sS -o "$TMP" -w '%{http_code}' -X "$1" -H "Authorization: $auth" -H 'Content-Type: application/json' "$API/$2/$3" ${4:+-d "$4"}
}
resolves() { # name ip → true when public DNS answers ip
  local got; got="$( (dig +short "$1" @1.1.1.1 2>/dev/null || nslookup "$1" 1.1.1.1 2>/dev/null | awk '/^Address: /{print $2}') | tail -1)"; [ "$got" = "$2" ]
}
case "$ACTION" in
  set)
    [ -n "$IP" ] || die "usage: dns.sh set <domain> <ip>"
    manual=1
    if [ -n "$auth" ]; then
      a="$(godaddy PUT A "$NAME" "[{\"data\":\"$IP\",\"ttl\":1800}]")"; b=200
      for sub in $SUBS; do r="$(godaddy PUT A "$sub.$NAME" "[{\"data\":\"$IP\",\"ttl\":1800}]")"; [ "$r" = 200 ] || b="$r"; done
      c="$(godaddy PUT MX "collabiq.$NAME" "[{\"data\":\"mail.$DOMAIN_NAME\",\"priority\":10,\"ttl\":1800}]")"
      if [ "$a" = 200 ] && [ "$b" = 200 ] && [ "$c" = 200 ]; then manual=0; say "GoDaddy: $DOMAIN_NAME and its service names → $IP; MX collabiq.$DOMAIN_NAME → mail.$DOMAIN_NAME"
      else warn "GoDaddy API refused ($a/$b/$c): $(head -c 200 "$TMP")"; fi
    fi
    if [ $manual = 1 ]; then
      cat <<MSG

  Add these DNS records at your DNS provider (TTL 30 min or less):
     A    $DOMAIN_NAME   → $IP
$(for sub in $SUBS; do printf '     A    %s   → %s\n' "$sub.$DOMAIN_NAME" "$IP"; done)
     MX   collabiq.$DOMAIN_NAME   → mail.$DOMAIN_NAME  (priority 10; only for CollabIQ mail from outside)
  (A wildcard *.$DOMAIN_NAME → $IP works instead of the five service names where your provider supports it.)
MSG
      [ "$DNS_WAIT" = 1 ] || exit 0
      echo "  Waiting until they resolve (checks every 20 s; Ctrl-C is safe, the install carries on)."
    fi
    [ "$DNS_WAIT" = 1 ] || exit 0
    for i in $(seq 1 180); do
      if resolves "$DOMAIN_NAME" "$IP"; then say "DNS resolves: $DOMAIN_NAME → $IP"; exit 0; fi
      sleep 20
    done
    die "DNS still doesn't resolve to $IP after an hour"
    ;;
  delete)
    if [ -n "$auth" ]; then
      for n in "$NAME" $(for sub in $SUBS; do echo "$sub.$NAME"; done); do s="$(godaddy DELETE A "$n")"; [ "$s" = 204 ] && say "GoDaddy: removed $n" || warn "GoDaddy: $n not removed ($s)"; done
      s="$(godaddy DELETE MX "collabiq.$NAME")"; [ "$s" = 204 ] && say "GoDaddy: removed MX collabiq.$NAME" || warn "GoDaddy: MX collabiq.$NAME not removed ($s)"
    else
      say "Remove at your DNS provider: A $DOMAIN_NAME, $(for sub in $SUBS; do printf '%s ' "$sub.$DOMAIN_NAME"; done)and MX collabiq.$DOMAIN_NAME"
    fi
    ;;
  *) die "usage: dns.sh set <domain> <ip> | delete <domain>";;
esac

#!/usr/bin/env bash
# make-env.sh <cloud> <public-ip>: DATA=snapshot only (maintainers' test environments, built from the development
# workspace with a copy of its data). The settings for one cloud in deploy/.out/<cloud>/ (mode 600, reused on redeploy):
#   .env                              service passwords (generated once), domain, AI key, CollabIQ passwords
#   secrets/appsettings.Production.json  the local application settings (AI, OAuth, storage, signing keys)
. "$(dirname "$0")/common.sh"
CLOUD="$1"; IP="$2"; DIR="$OUT/$CLOUD"; mkdir -p "$DIR/secrets"; chmod 700 "$OUT" "$DIR" "$DIR/secrets"
DOMAIN="$(app_domain "$CLOUD")"
LDB_ENV="${LOCAL_DATABASES:-$HOME/local-databases}/.env"
ldb() { [ -f "$LDB_ENV" ] && grep -m1 "^$1=" "$LDB_ENV" | cut -d= -f2- | sed -e 's/^"//' -e 's/"$//' || true; }
rand() { python3 -c 'import secrets; print(secrets.token_urlsafe(24))'; }
# values already generated for this environment (read before writing: the databases keep their first passwords)
OLD="$(cat "$DIR/.env" 2>/dev/null || true)"
keep() { printf '%s\n' "$OLD" | grep -E "^$1=" | head -1 | cut -d= -f2- || true; }
val() { local v; v="$(keep "$1")"; [ -n "$v" ] && echo "$v" || echo "$2"; }
anthropic="$(sed -nE 's/^(export )?ANTHROPIC_API_KEY=//p' "$LD/.env.anthropic" | head -1 | tr -d "\"'" || true)"
openai="$(sed -nE 's/^(export )?OPENAI_API_KEY=//p' "$LD/.env.openai" | head -1 | tr -d "\"'" || true)"
[ -n "$openai" ] || warn "no OPENAI_API_KEY in local-dev/.env.openai: transcripts and dictation will fail"
[ -n "$anthropic" ] || warn "no ANTHROPIC_API_KEY in local-dev/.env.anthropic: AI features will fail"
superadmin="${ADMIN_EMAIL:-${VP_SUPERADMIN_EMAIL:-}}"
[ -n "$superadmin" ] || warn "no ADMIN_EMAIL: nobody new can become Superadmin (the copied data keeps its users)"
# CollabIQ passwords must match the mail and calendar accounts copied from local development
set -a; . "$LD/collab/.env"; set +a
umask 077
cat > "$DIR/.env.new" <<ENV
COMPOSE_FILE=compose.yml:compose.domain.yml
COMPOSE_PROFILES=engines,airflow,collab,samples
DOMAIN=$DOMAIN
# CollabIQ addresses: firstname.lastname@collabiq.<domain> — one mail domain per environment, so mail
# from outside reaches the inbox of the environment it was sent to (MX collabiq.<domain> → mail.<domain>)
MAIL_DOMAIN=collabiq.$DOMAIN
PUBLIC_IP=$IP
BOOTSTRAP_SUPERADMIN_EMAIL=$superadmin
POSTGRES_PASSWORD=$(val POSTGRES_PASSWORD "$(rand)")
# signs access tokens; per environment (production refuses development keys)
JWT_SIGNING_KEY=$(val JWT_SIGNING_KEY "$(python3 -c 'import secrets,base64; print(base64.b64encode(secrets.token_bytes(48)).decode())')")
# Data Protection application name of local development (its backend folder + "/"): the copied data was encrypted under it
DP_APP_NAME=$(cd "$DEPLOY/../ValuePulse.Backend-master/ValuePulse.Backend" && pwd)/
ARANGO_ROOT_PASSWORD=$(val ARANGO_ROOT_PASSWORD "$(rand)")
QDRANT_API_KEY=$(val QDRANT_API_KEY "$(rand)")
AIRFLOW_ADMIN_PASSWORD=$(val AIRFLOW_ADMIN_PASSWORD "$(rand)")
TOOLS_USER=valuepulse
TOOLS_PASSWORD=$(val TOOLS_PASSWORD "$(rand)")
ANTHROPIC_API_KEY=$anthropic
OPENAI_API_KEY=$openai
MAIL_PASSWORD_SYSTEM=$MAIL_PASSWORD_SYSTEM
MAIL_MASTER_PASSWORD=$MAIL_MASTER_PASSWORD
CALDAV_PASSWORD=$CALDAV_PASSWORD
JICOFO_AUTH_PASSWORD=$(val JICOFO_AUTH_PASSWORD "$(rand)")
JVB_AUTH_PASSWORD=$(val JVB_AUTH_PASSWORD "$(rand)")
JIGASI_XMPP_PASSWORD=$(val JIGASI_XMPP_PASSWORD "$(rand)")
JIBRI_RECORDER_PASSWORD=$(val JIBRI_RECORDER_PASSWORD "$(rand)")
JIBRI_XMPP_PASSWORD=$(val JIBRI_XMPP_PASSWORD "$(rand)")
# sample source databases (copies of ~/local-databases): same users and passwords, so the copied connections sign in
SRC_PG_USER='$(ldb POSTGRES_USER)'
SRC_PG_PASSWORD='$(ldb POSTGRES_PASSWORD)'
SRC_MYSQL_ROOT_PASSWORD='$(ldb MYSQL_ROOT_PASSWORD)'
SRC_MYSQL_USER='$(ldb MYSQL_USER)'
SRC_MYSQL_PASSWORD='$(ldb MYSQL_PASSWORD)'
SRC_MSSQL_SA_PASSWORD='$(ldb MSSQL_SA_PASSWORD)'
SRC_MSSQL_APP_USER='$(ldb MSSQL_APP_USER)'
SRC_MSSQL_APP_PASSWORD='$(ldb MSSQL_APP_PASSWORD)'
SRC_ORACLE_PASSWORD='$(ldb ORACLE_PASSWORD)'
SRC_ORACLE_APP_USER='$(ldb APP_USER)'
SRC_ORACLE_APP_PASSWORD='$(ldb APP_USER_PASSWORD)'
ENV
mv "$DIR/.env.new" "$DIR/.env"
cp "$WS/ValuePulse.Backend-master/ValuePulse.Backend/appsettings.json" "$DIR/secrets/appsettings.Production.json"
chmod 600 "$DIR/.env" "$DIR/secrets/appsettings.Production.json"
say "Settings for $DOMAIN in deploy/.out/$CLOUD (passwords not shown)"

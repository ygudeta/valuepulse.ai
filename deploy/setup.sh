#!/usr/bin/env bash
# ValuePulse in Docker, one command. Needs Docker (with Compose v2.24 or later) and nothing else; AI keys are asked for.
#
#   ./setup.sh [up] [options]     generate settings (first run), build, migrate, start; safe to run again to update
#   ./setup.sh signin-link        print the administrator's sign-in link
#   ./setup.sh samples            same as up --with-samples --no-build: (re)load the sample databases, then the seed
#   ./setup.sh seed               run seed/seed.sh again
#   ./setup.sh status | logs [service] | stop | down [--volumes]
#
# Options for up:
#   --email ADDRESS        administrator: the first sign-in with this email becomes Superadmin (or VP_ADMIN_EMAIL)
#   --with LIST            optional parts, comma separated: engines (Trino, Spark), airflow, collab (mail, calendar,
#                          video), or all
#   --with-samples         also start the sample source databases (PostgreSQL, MySQL, SQL Server, Oracle), load the
#                          BIRD dev set and the DecisionIQ samples into them, then run seed/seed.sh if it exists
#   --sample-engines LIST  with --with-samples: which engines (default postgres,mysql,sqlserver,oracle)
#   --domain NAME          a server with a public domain: HTTPS on 80/443 (DNS for NAME must point here)
#   --port N               without a domain: the app's port on 127.0.0.1 (default 8080)
#   --project NAME         Docker Compose project name (default valuepulse); lets two installs share one Docker host
#   --no-build             start the images already built
#   --yes                  never prompt (use environment variables and defaults)
#
# Settings are kept in deploy/.env and deploy/api.env (generated, mode 600, never committed). Environment variables
# read on each run when set: ANTHROPIC_API_KEY, OPENAI_API_KEY, GOOGLE_CLIENT_ID/SECRET, MICROSOFT_CLIENT_ID/SECRET/
# TENANT_ID, GITHUB_CLIENT_ID/SECRET, PUBLIC_IP, VP_HTTP_PORT, VP_MEET_PORT, VP_WEBMAIL_PORT, JVB_PORT.
set -euo pipefail
DEPLOY="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(dirname "$DEPLOY")"
ENV_FILE="$DEPLOY/.env"
API_ENV="$DEPLOY/api.env"

say() { printf '\033[1;34m▸ %s\033[0m\n' "$*"; }
warn() { printf '\033[1;33m! %s\033[0m\n' "$*" >&2; }
die() { printf '\033[1;31m✗ %s\033[0m\n' "$*" >&2; exit 1; }
usage() { sed -n '2,28p' "$0" | sed 's/^# \{0,1\}//'; }

# ---------------------------------------------------------------- arguments
CMD=up
case "${1:-}" in
  help|-h|--help) usage; exit 0;;
  up|signin-link|samples|seed|status|logs|stop|down) CMD="$1"; shift;;
esac
EMAIL="${VP_ADMIN_EMAIL:-}"; WITH=""; SAMPLES=0; SAMPLE_ENGINES_ARG=""; DOMAIN_ARG=""; PORT_ARG=""; PROJECT_ARG=""
BUILD=1; YES=0; VOLUMES=0; LOG_SVC=""
while [ $# -gt 0 ]; do
  case "$1" in
    --email) EMAIL="$2"; shift;;
    --with) WITH="$2"; shift;;
    --with-samples) SAMPLES=1;;
    --sample-engines) SAMPLE_ENGINES_ARG="$2"; shift;;
    --domain) DOMAIN_ARG="$2"; shift;;
    --port) PORT_ARG="$2"; shift;;
    --project) PROJECT_ARG="$2"; shift;;
    --no-build) BUILD=0;;
    --yes|-y) YES=1;;
    --volumes) VOLUMES=1;;
    -*) die "unknown option $1 (./setup.sh help)";;
    *) LOG_SVC="$1";;
  esac
  shift
done
[ -t 0 ] || YES=1
[ "$CMD" = samples ] && { CMD=up; SAMPLES=1; BUILD=0; }

# ---------------------------------------------------------------- Docker
command -v docker >/dev/null || die "Docker is required: https://docs.docker.com/get-docker/"
docker info >/dev/null 2>&1 || die "Docker is installed but not running (start Docker Desktop, Colima, or the docker service)"
cv="$(docker compose version --short 2>/dev/null || true)"
[ -n "$cv" ] || die "Docker Compose v2 is required (the 'docker compose' command)"
cmaj="${cv%%.*}"; crest="${cv#*.}"; cmin="${crest%%.*}"
{ [ "${cmaj#v}" -gt 2 ] || { [ "${cmaj#v}" -eq 2 ] && [ "$cmin" -ge 24 ]; }; } 2>/dev/null \
  || die "Docker Compose $cv is too old: 2.24 or later is needed"
dc() { (cd "$DEPLOY" && docker compose "$@"); }

# ---------------------------------------------------------------- settings
OLD="$(cat "$ENV_FILE" 2>/dev/null || true)"
keep() { printf '%s\n' "$OLD" | sed -n "s/^$1=//p" | head -1 | sed -e "s/^'//" -e "s/'\$//"; }
val() { local v; v="$(keep "$1")"; [ -n "$v" ] && printf '%s' "$v" || printf '%s' "$2"; }
rand() { LC_ALL=C tr -dc 'A-Za-z0-9' </dev/urandom 2>/dev/null | head -c "${1:-32}" || true; }
b64key() { head -c 48 /dev/urandom | base64 | tr -d '\n'; }
ask() { # name, prompt, secret(0/1) → value from the terminal (empty when not interactive)
  local v=""; [ "$YES" = 1 ] && { printf ''; return; }
  if [ "${3:-0}" = 1 ]; then read -r -s -p "$2" v </dev/tty; echo >&2; else read -r -p "$2" v </dev/tty; fi
  printf '%s' "$v"
}

if [ "$CMD" != up ]; then
  [ -f "$ENV_FILE" ] || die "not set up yet: run ./setup.sh first"
  set -a; . "$ENV_FILE"; set +a
fi

write_settings() {
  PROJECT="${PROJECT_ARG:-$(val COMPOSE_PROJECT_NAME valuepulse)}"
  case "$PROJECT" in *[!a-z0-9_-]*|"") die "--project: lowercase letters, digits, - and _ only";; esac
  local vpname; vpname="$(val VP_NAME "$([ "$PROJECT" = valuepulse ] && echo vp || echo "$PROJECT")")"

  # domain (server) or local
  DOMAIN="${DOMAIN_ARG:-$(val DOMAIN localhost)}"
  case "$DOMAIN" in *[!A-Za-z0-9.-]*) die "--domain: a host name such as valuepulse.example.com";; esac
  if [ "$DOMAIN" = localhost ]; then MODE=local; else MODE=domain; fi

  EMAIL="${EMAIL:-$(keep BOOTSTRAP_SUPERADMIN_EMAIL)}"
  [ -n "$EMAIL" ] || EMAIL="$(ask email 'Administrator email (its first sign-in becomes Superadmin): ')"
  case "$EMAIL" in *@*.*) ;; *) die "an administrator email is needed: ./setup.sh --email you@example.com";; esac
  case "$EMAIL" in *[\ \'\"\$\`\\]*) die "that email has characters it can't contain";; esac

  # AI keys: environment > kept > prompt
  ANTHROPIC="${ANTHROPIC_API_KEY:-$(keep ANTHROPIC_API_KEY)}"
  OPENAI="${OPENAI_API_KEY:-$(keep OPENAI_API_KEY)}"
  if [ -z "$ANTHROPIC" ] && [ -z "$(keep ANTHROPIC_ASKED)" ]; then
    ANTHROPIC="$(ask anthropic 'Anthropic API key (chat, agents, documents; Enter to skip): ' 1)"
  fi
  if [ -z "$OPENAI" ] && [ -z "$(keep OPENAI_ASKED)" ]; then
    OPENAI="$(ask openai 'OpenAI API key (search index, web search, dictation, transcripts; Enter to skip): ' 1)"
  fi
  for k in "$ANTHROPIC" "$OPENAI"; do case "$k" in *[!A-Za-z0-9_.:-]*) die "an API key has unexpected characters";; esac; done

  # optional parts
  local profiles
  profiles="$(val COMPOSE_PROFILES "")"
  if [ -n "$WITH" ]; then
    [ "$WITH" = all ] && WITH="engines,airflow,collab"
    for p in $(echo "$WITH" | tr ',' ' '); do
      case "$p" in engines|airflow|collab) ;; *) die "--with: engines, airflow, collab or all (not $p; samples: --with-samples)";; esac
      case ",$profiles," in *",$p,"*) ;; *) profiles="${profiles:+$profiles,}$p";; esac
    done
  fi
  # sample engines: one profile each (samples-postgres …), so only the chosen ones start
  if [ "$SAMPLES" = 1 ]; then
    local engines e; engines="${SAMPLE_ENGINES_ARG:-$(val SAMPLE_ENGINES postgres,mysql,sqlserver,oracle)}"
    profiles="$(printf '%s' "$profiles" | tr ',' '\n' | grep -v '^samples' | paste -sd, - || true)"
    for e in $(echo "$engines" | tr ',' ' '); do
      case "$e" in postgres|mysql|sqlserver|oracle) profiles="${profiles:+$profiles,}samples-$e";; *) die "--sample-engines: postgres, mysql, sqlserver, oracle (not $e)";; esac
    done
  fi
  PROFILES="$profiles"
  has() { case ",$PROFILES," in *",$1,"*) return 0;; esac; return 1; }

  local http_port meet_port webmail_port app_url meet_url webmail_url mail_domain mail_host airflow_pub public_ip
  http_port="${PORT_ARG:-${VP_HTTP_PORT:-$(val VP_HTTP_PORT 8080)}}"
  meet_port="${VP_MEET_PORT:-$(val VP_MEET_PORT 8443)}"; webmail_port="${VP_WEBMAIL_PORT:-$(val VP_WEBMAIL_PORT 8090)}"
  if [ "$MODE" = local ]; then
    app_url="http://localhost:$http_port"; meet_url="http://localhost:$meet_port"; webmail_url="http://localhost:$webmail_port"
    mail_domain=collab.local; mail_host=mail.collab.local; airflow_pub="http://localhost"; public_ip=127.0.0.1
    COMPOSE_FILES="compose.yml:compose.local.yml"; CADDY=Caddyfile.local
    has collab && COMPOSE_FILES="$COMPOSE_FILES:compose.local-collab.yml"
  else
    app_url="https://$DOMAIN"; meet_url="https://meet.$DOMAIN"; webmail_url="https://mail.$DOMAIN"
    mail_domain="collabiq.$DOMAIN"; mail_host="mail.$DOMAIN"; airflow_pub="https://airflow.$DOMAIN"
    public_ip="${PUBLIC_IP:-$(val PUBLIC_IP "$(curl -fsS --max-time 5 https://api.ipify.org 2>/dev/null || echo 127.0.0.1)")}"
    COMPOSE_FILES="compose.yml:compose.domain.yml"; CADDY=Caddyfile
  fi
  APP_URL="$app_url"

  local tools_pw tools_hash
  tools_pw="$(val TOOLS_PASSWORD "$(rand 24)")"; tools_hash="$(keep TOOLS_PASSWORD_HASH)"
  if [ "$MODE" = domain ] && [ -z "$tools_hash" ]; then
    tools_hash="$(docker run --rm caddy:2.8.4 caddy hash-password --plaintext "$tools_pw")"
  fi

  umask 077
  cat > "$ENV_FILE.new" <<ENV
# Generated by setup.sh (kept across runs: the databases keep their first passwords). Never commit this file.
COMPOSE_PROJECT_NAME=$PROJECT
COMPOSE_FILE=$COMPOSE_FILES
COMPOSE_PROFILES=$PROFILES
VP_NAME=$vpname
VP_SRC_NAME=$(val VP_SRC_NAME "$([ "$PROJECT" = valuepulse ] && echo local || echo "$PROJECT-src")")
CADDYFILE=$CADDY
DOMAIN=$DOMAIN
APP_URL=$app_url
VP_HTTP_PORT=$http_port
VP_MEET_PORT=$meet_port
VP_WEBMAIL_PORT=$webmail_port
JVB_PORT=${JVB_PORT:-$(val JVB_PORT 10000)}
PUBLIC_IP=$public_ip
BOOTSTRAP_SUPERADMIN_EMAIL=$EMAIL
SETUP_SIGNIN_TOKEN=$(val SETUP_SIGNIN_TOKEN "$(rand 43)")
ANTHROPIC_API_KEY=$ANTHROPIC
OPENAI_API_KEY=$OPENAI
ANTHROPIC_ASKED=1
OPENAI_ASKED=1
GOOGLE_CLIENT_ID=${GOOGLE_CLIENT_ID:-$(keep GOOGLE_CLIENT_ID)}
GOOGLE_CLIENT_SECRET=${GOOGLE_CLIENT_SECRET:-$(keep GOOGLE_CLIENT_SECRET)}
MICROSOFT_CLIENT_ID=${MICROSOFT_CLIENT_ID:-$(keep MICROSOFT_CLIENT_ID)}
MICROSOFT_CLIENT_SECRET=${MICROSOFT_CLIENT_SECRET:-$(keep MICROSOFT_CLIENT_SECRET)}
MICROSOFT_TENANT_ID=${MICROSOFT_TENANT_ID:-$(val MICROSOFT_TENANT_ID common)}
GITHUB_CLIENT_ID=${GITHUB_CLIENT_ID:-$(keep GITHUB_CLIENT_ID)}
GITHUB_CLIENT_SECRET=${GITHUB_CLIENT_SECRET:-$(keep GITHUB_CLIENT_SECRET)}
POSTGRES_PASSWORD=$(val POSTGRES_PASSWORD "$(rand)")
JWT_SIGNING_KEY=$(val JWT_SIGNING_KEY "$(b64key)")
DP_APP_NAME=$(val DP_APP_NAME valuepulse)
ARANGO_ROOT_PASSWORD=$(val ARANGO_ROOT_PASSWORD "$(rand)")
QDRANT_API_KEY=$(val QDRANT_API_KEY "$(rand)")
AIRFLOW_ADMIN_PASSWORD=$(val AIRFLOW_ADMIN_PASSWORD "$(rand)")
AIRFLOW_URL=$(has airflow && echo http://vp-airflow:8080/api/v1 || true)
AIRFLOW_PUBLIC_URL=$airflow_pub
TOOLS_USER=valuepulse
TOOLS_PASSWORD=$tools_pw
TOOLS_PASSWORD_HASH='$tools_hash'
MAIL_DOMAIN=$mail_domain
MAIL_HOSTNAME=$mail_host
MEET_URL=$meet_url
WEBMAIL_URL=$webmail_url
COLLAB_MAIL_HOST=$(has collab && echo vp-collab-mail || true)
COLLAB_CALDAV_URL=$(has collab && echo http://vp-collab-calendar:5232 || true)
MAIL_PASSWORD_SYSTEM=$(val MAIL_PASSWORD_SYSTEM "$(rand)")
MAIL_MASTER_PASSWORD=$(val MAIL_MASTER_PASSWORD "$(rand)")
CALDAV_PASSWORD=$(val CALDAV_PASSWORD "$(rand)")
JICOFO_AUTH_PASSWORD=$(val JICOFO_AUTH_PASSWORD "$(rand)")
JVB_AUTH_PASSWORD=$(val JVB_AUTH_PASSWORD "$(rand)")
JIGASI_XMPP_PASSWORD=$(val JIGASI_XMPP_PASSWORD "$(rand)")
JIBRI_RECORDER_PASSWORD=$(val JIBRI_RECORDER_PASSWORD "$(rand)")
JIBRI_XMPP_PASSWORD=$(val JIBRI_XMPP_PASSWORD "$(rand)")
SAMPLE_ENGINES=${SAMPLE_ENGINES_ARG:-$(val SAMPLE_ENGINES postgres,mysql,sqlserver,oracle)}
SRC_PG_USER=appuser
SRC_PG_PASSWORD=$(val SRC_PG_PASSWORD "$(rand)")
SRC_MYSQL_ROOT_PASSWORD=$(val SRC_MYSQL_ROOT_PASSWORD "$(rand)")
SRC_MYSQL_USER=appuser
SRC_MYSQL_PASSWORD=$(val SRC_MYSQL_PASSWORD "$(rand)")
SRC_MSSQL_SA_PASSWORD=$(val SRC_MSSQL_SA_PASSWORD "Vp1$(rand 29)")
SRC_MSSQL_APP_USER=appuser
SRC_MSSQL_APP_PASSWORD=$(val SRC_MSSQL_APP_PASSWORD "Vp1$(rand 29)")
SRC_ORACLE_PASSWORD=$(val SRC_ORACLE_PASSWORD "Vp$(rand 30)")
SRC_ORACLE_APP_USER=appuser
SRC_ORACLE_APP_PASSWORD=$(val SRC_ORACLE_APP_PASSWORD "Vp$(rand 30)")
ENV
  mv "$ENV_FILE.new" "$ENV_FILE"
  set -a; . "$ENV_FILE"; set +a

  # application settings only this install has (environment variables for the API; see compose.yml env_file)
  local origin_host; origin_host="${APP_URL#*://}"; origin_host="${origin_host%%:*}"
  cat > "$API_ENV.new" <<ENV
# Generated by setup.sh from deploy/.env on every run. Never commit this file.
# First sign-in without an identity provider: ./setup.sh signin-link
Authentication__SetupSignIn__Email=$EMAIL
Authentication__SetupSignIn__Token=$SETUP_SIGNIN_TOKEN
Authentication__Provisioning__BootstrapProviders__0=google
Authentication__Provisioning__BootstrapProviders__1=setup
Authentication__Provisioning__BootstrapProviders__2=microsoft
# identity providers (empty = off): Google, Microsoft Entra, GitHub
Authentication__Bff__Google__ClientId=$GOOGLE_CLIENT_ID
Authentication__Bff__Google__ClientSecret=$GOOGLE_CLIENT_SECRET
Authentication__Bff__Microsoft__ClientId=$MICROSOFT_CLIENT_ID
Authentication__Bff__Microsoft__ClientSecret=$MICROSOFT_CLIENT_SECRET
Authentication__Bff__Microsoft__TenantId=$MICROSOFT_TENANT_ID
Authentication__Bff__GitHub__ClientId=$GITHUB_CLIENT_ID
Authentication__Bff__GitHub__ClientSecret=$GITHUB_CLIENT_SECRET
Authentication__Bff__GitHubProduction__ClientId=
Authentication__Bff__UseProductionGitHub=false
# this install's address replaces the defaults in appsettings.json
Authentication__Bff__AllowedReturnUrlHosts__1=$origin_host
Authentication__Bff__AllowedReturnUrlHosts__2=$origin_host
Cors__PlatformOrigins__1=$APP_URL
Cors__PlatformOrigins__2=$APP_URL
Cors__PlatformOrigins__3=$APP_URL
Cors__EmailOrigins__0=$APP_URL
Cors__EmailOrigins__1=$APP_URL
# plain http on this computer (no --domain): session cookies follow the request instead of always being Secure
Authentication__Bff__Cookie__AllowHttp=$([ "$MODE" = local ] && echo true || echo false)
# AI: Claude for chat and agents; OpenAI for embeddings (search), web search, dictation and transcripts
Anthropic__ApiKey=$ANTHROPIC_API_KEY
OpenAi__Key=$OPENAI_API_KEY
OpenAI__ApiKey=$OPENAI_API_KEY
Ai__Defaults__Embeddings__ApiKey=$OPENAI_API_KEY
ExternalSearch__OpenAiStandardKey=$OPENAI_API_KEY
# no Azure OpenAI unless configured here
AzureOpenAI__Endpoint=
AiOrchestrator__Endpoint=
ExternalSearch__Endpoint=
ENV
  mv "$API_ENV.new" "$API_ENV"
  umask 022

  # files compose mounts
  mkdir -p "$DEPLOY/secrets" "$DEPLOY/collab/mail-config"
  [ -f "$DEPLOY/secrets/appsettings.Production.json" ] || { echo '{}' > "$DEPLOY/secrets/appsettings.Production.json"; chmod 600 "$DEPLOY/secrets/appsettings.Production.json"; }
  has collab && collab_config
  return 0
}

# CollabIQ configuration in deploy/collab (first run only): templates, a self-signed certificate for the internal mail
# server, the service mail account and master user, the calendar service account
collab_config() {
  local C="$DEPLOY/collab"
  [ -f "$C/.generated" ] && return 0
  say "CollabIQ configuration (deploy/collab)"
  mkdir -p "$C/certs" "$C/mail-config" "$C/radicale-data/collections" "$C/radicale-config" "$C/jitsi"
  cp "$DEPLOY/collab-template/jitsi/"* "$C/jitsi/"
  local origin; origin="$APP_URL"
  sed "s#__APP_ORIGIN__#$origin#" "$DEPLOY/collab-template/jitsi/custom-config.js" > "$C/jitsi/custom-config.js"
  cp "$DEPLOY/collab-template/radicale-config/config" "$C/radicale-config/config"
  cp "$DEPLOY/collab-template/webmail-ssl.php" "$C/webmail-ssl.php"
  ( umask 077; printf 'collab:%s\n' "$CALDAV_PASSWORD" > "$C/radicale-config/users" )
  docker run --rm -v "$C/certs:/c" postgres:17-bookworm sh -c \
    "openssl req -x509 -newkey rsa:2048 -nodes -days 3650 -subj '/CN=$MAIL_HOSTNAME' -keyout /c/mail.key -out /c/mail.crt 2>/dev/null && chmod 644 /c/mail.key /c/mail.crt"
  local img=docker.io/mailserver/docker-mailserver:14.0.0
  local h1 h2
  h1="$(docker run --rm -e P="$MAIL_PASSWORD_SYSTEM" "$img" sh -c 'doveadm pw -s SHA512-CRYPT -p "$P"' | tr -d '\r')"
  h2="$(docker run --rm -e P="$MAIL_MASTER_PASSWORD" "$img" sh -c 'doveadm pw -s SHA512-CRYPT -p "$P"' | tr -d '\r')"
  [ -n "$h1" ] && [ -n "$h2" ] || die "could not hash the mail passwords"
  printf 'collab@%s|%s\n' "$MAIL_DOMAIN" "$h1" > "$C/mail-config/postfix-accounts.cf"
  printf 'vpmaster|%s\n' "$h2" > "$C/mail-config/dovecot-masters.cf"
  chmod 600 "$C/mail-config/"*.cf
  touch "$C/.generated"
}

wait_for() { # what, seconds, command…
  local what="$1" secs="$2"; shift 2
  local i=0
  while [ "$i" -lt "$secs" ]; do "$@" >/dev/null 2>&1 && return 0; sleep 3; i=$((i + 3)); done
  warn "$what is not ready after ${secs}s"; return 1
}

signin_link() { printf '%s/api/bff/setup-signin?token=%s\n' "$APP_URL" "$SETUP_SIGNIN_TOKEN"; }

arango_bootstrap() {
  # the schema files go in through stdin, so nothing needs to be shared with the Docker host
  tar -C "$DEPLOY/remote" -cf - arango_bootstrap.py arango-schema.json | docker run -i --rm \
    --network "${COMPOSE_PROJECT_NAME}_default" -e ARANGO_URL=http://vp-arangodb:8529 -e ARANGO_ROOT_PASSWORD -e ARANGO_WAIT_SECONDS=120 \
    python:3.12-slim sh -c 'mkdir -p /w && tar -xf - -C /w && python /w/arango_bootstrap.py' | sed 's/^/  /'
}

load_samples() {
  say "Sample databases: start $(echo "$SAMPLE_ENGINES" | tr ',' ' ')"
  local svcs=""; for e in $(echo "$SAMPLE_ENGINES" | tr ',' ' '); do
    case "$e" in postgres|mysql|sqlserver|oracle) svcs="$svcs db-$e";; *) die "sample engine $e: postgres, mysql, sqlserver or oracle";; esac
  done
  # shellcheck disable=SC2086
  dc up -d $svcs
  dc --profile tools build samples-loader
  dc --profile tools run --rm samples-loader
  run_seed
}

run_seed() {
  local hook="$ROOT/seed/seed.sh"
  if [ ! -f "$hook" ]; then say "No seed/seed.sh: sample databases loaded, no sample products created"; return 0; fi
  say "Seed hook: seed/seed.sh"
  # what the hook gets: where the app is, how to sign in, how to reach the sample databases (inside the compose network)
  VP_APP_URL="$APP_URL" VP_API_URL="$APP_URL/api" VP_SIGNIN_URL="$(signin_link)" VP_ADMIN_EMAIL="$BOOTSTRAP_SUPERADMIN_EMAIL" \
  VP_DEPLOY_DIR="$DEPLOY" VP_COMPOSE_PROJECT="$COMPOSE_PROJECT_NAME" VP_NETWORK="${COMPOSE_PROJECT_NAME}_default" \
  VP_SAMPLE_ENGINES="$SAMPLE_ENGINES" \
    bash "$hook"
}

summary() {
  cat <<MSG

  ValuePulse is running: $APP_URL
  Sign in (administrator $BOOTSTRAP_SUPERADMIN_EMAIL): ./setup.sh signin-link   prints a private link; open it in your browser
$( [ -n "$GOOGLE_CLIENT_ID$MICROSOFT_CLIENT_ID$GITHUB_CLIENT_ID" ] && echo "  Or sign in with the configured identity provider; redirect URI: $APP_URL/signin-<google|microsoft|github>")
$( [ -z "$ANTHROPIC_API_KEY" ] && echo "  ! No Anthropic key: chat and AI features won't answer. Add one: ANTHROPIC_API_KEY=… ./setup.sh")
$( [ -z "$OPENAI_API_KEY" ] && echo "  ! No OpenAI key: search indexing, web search, dictation and transcripts are off. Add one: OPENAI_API_KEY=… ./setup.sh")
  Optional parts running: ${COMPOSE_PROFILES:-none}  (add more: ./setup.sh --with engines,airflow,collab | --with-samples)
  Status / logs / stop:   ./setup.sh status | ./setup.sh logs api | ./setup.sh stop
MSG
}

# ---------------------------------------------------------------- commands
case "$CMD" in
  signin-link) signin_link; exit 0;;
  status) dc ps --format 'table {{.Service}}\t{{.Status}}'; exit 0;;
  logs) dc logs --tail 200 ${LOG_SVC:+"$LOG_SVC"}; exit 0;;
  stop) dc stop; exit 0;;
  down)
    if [ "$VOLUMES" = 1 ]; then
      [ "$YES" = 1 ] || [ "$(ask c "Delete all ValuePulse data of project $COMPOSE_PROJECT_NAME? Type yes: ")" = yes ] || die "kept"
      dc --profile '*' down -v --remove-orphans
    else dc --profile '*' down --remove-orphans; fi
    exit 0;;
  seed) run_seed; exit 0;;
esac

say "Settings (deploy/.env, deploy/api.env; passwords generated once, not shown)"
write_settings

if [ "$MODE" = local ]; then
  # ports this install publishes that something else already uses (UDP JVB_PORT can't be checked this way)
  ours="$(dc ps --format '{{.Ports}}' 2>/dev/null || true)"
  ports="$VP_HTTP_PORT"; case ",$COMPOSE_PROFILES," in *,collab,*) ports="$ports $VP_MEET_PORT $VP_WEBMAIL_PORT";; esac
  for p in $ports; do
    case "$ours" in *"127.0.0.1:$p->"*) continue;; esac
    if (exec 3<>"/dev/tcp/127.0.0.1/$p") 2>/dev/null; then
      die "port $p is in use: choose another with --port (the app) or VP_MEET_PORT / VP_WEBMAIL_PORT / JVB_PORT (CollabIQ)"
    fi
  done
fi

if [ "$BUILD" = 1 ]; then
  # WorkIQ editors (documents, sheets, decks, PDFs; MIT/Apache-2.0, see their NOTICE files): built bundles are too big
  # for git, so they come from a release file once and are baked into the web image. WORKIQ_EDITORS_URL=none skips them.
  WEB_PUBLIC="$ROOT/frontend/public"; [ -d "$ROOT/frontend" ] || WEB_PUBLIC="$ROOT/web-spa-client-prod/public"
  EDITORS_URL="${WORKIQ_EDITORS_URL:-https://github.com/ygudeta/valuepulse.ai/releases/download/workiq-editors-v1/workiq-editors-v1.tar.gz}"
  EDITORS_SHA="${WORKIQ_EDITORS_SHA256:-5b4fb15d81fa5bedd19265581486741f05a5b9e9789d4f2e472b9f7167a5d9a8}"
  if [ ! -d "$WEB_PUBLIC/workiq/wordcraft" ] && [ "$EDITORS_URL" != none ]; then
    say "WorkIQ editors (about 70 MB, once)"
    tmp="$(mktemp)"
    if curl -fsSL "$EDITORS_URL" -o "$tmp" \
      && { [ -z "$EDITORS_SHA" ] || [ "$( (shasum -a 256 "$tmp" 2>/dev/null || sha256sum "$tmp") | cut -d' ' -f1)" = "$EDITORS_SHA" ]; }; then
      mkdir -p "$WEB_PUBLIC" && tar -xzf "$tmp" -C "$WEB_PUBLIC"
    else
      warn "couldn't download the WorkIQ editors (or the checksum didn't match): documents, sheets and decks won't open in WorkIQ until you run ./setup.sh again"
    fi
    rm -f "$tmp"
  fi
  say "Build images (first time 10-20 min)"
  dc build
  dc --profile tools build migrate
fi

say "Databases"
dc up -d --wait postgres
dc up -d arangodb qdrant
arango_bootstrap

say "Database migrations"
dc --profile tools run --rm migrate

say "Start"
dc up -d --remove-orphans
wait_for "the API" 300 dc exec -T api curl -fsS http://localhost:8080/health \
  || { dc logs --tail 40 api; die "the API didn't start (./setup.sh logs api)"; }
wait_for "the web app" 60 dc exec -T web wget -q -O /dev/null http://127.0.0.1:80/ || true

if [ "$SAMPLES" = 1 ]; then load_samples; fi
summary

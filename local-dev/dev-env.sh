# Sourced by run-backend.sh (and test runs): local service settings.
HERE="${HERE:-$(cd "$(dirname "${BASH_SOURCE[0]:-$0}")" && pwd)}"
# Local services (ArangoDB, Qdrant, sqlglot, Airflow in Docker: local-dev/services). Credentials from the private
# local-dev/.env.services; without it the backend uses the shared server in appsettings.json.
if [ -f "$HERE/.env.services" ]; then
  set -a; . "$HERE/.env.services"; set +a
  export Arango__serverUrl="http://127.0.0.1:8529/" Arango__dbName="ValuePulse" Arango__username="root" Arango__password="$ARANGO_ROOT_PASSWORD"
  export Qdrant__Host="127.0.0.1" Qdrant__Port="6333" Qdrant__ApiKey="$QDRANT_API_KEY" Qdrant__Https="false"
  export SqlGlot__BaseUrl="http://127.0.0.1:8000"
  export DecisionIq__BaseUrl="http://127.0.0.1:8001"
  # dashboards emailed as PDF (vp-gotenberg); without it subscriptions attach the PowerPoint deck
  export Render__GotenbergUrl="http://127.0.0.1:3010"
  export Auth__DevSessionBridge="true"   # local testing only: POST /bff/dev/session turns a dev token into a browser session
  export Airflow__BaseUrl="http://127.0.0.1:8080/api/v1" Airflow__Username="airflow" Airflow__Password="$AIRFLOW_ADMIN_PASSWORD"
fi
# CollabIQ (local mail, calendar and Jitsi in Docker: local-dev/collab). Passwords from the private collab/.env.
if [ -f "$HERE/collab/.env" ]; then
  set -a; . "$HERE/collab/.env"; set +a
  export Collab__MailDomain="collab.local" Collab__SmtpHost="127.0.0.1" Collab__SmtpPort="2587" \
    Collab__SmtpUser="collab@collab.local" Collab__SmtpPassword="$MAIL_PASSWORD_SYSTEM" Collab__TrustLocalCertificates="true" \
    Collab__CalDavUrl="http://127.0.0.1:5232" Collab__CalDavUser="collab" Collab__CalDavPassword="$CALDAV_PASSWORD" \
    Collab__AppUrl="https://localhost:7771" \
    Collab__MeetUrl="https://localhost:8443" Collab__WebmailUrl="http://localhost:8090" \
    Collab__ImapHost="127.0.0.1" Collab__ImapPort="2143" Collab__MasterUser="vpmaster" Collab__MasterPassword="$MAIL_MASTER_PASSWORD" \
    Collab__MailAccountsFile="$COLLAB_DATA/mail-config/postfix-accounts.cf"
fi

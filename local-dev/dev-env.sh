# Sourced by run-backend.sh (and test runs): local service settings.
HERE="${HERE:-$(cd "$(dirname "${BASH_SOURCE[0]:-$0}")" && pwd)}"
# Local services (ArangoDB, Qdrant, sqlglot, Airflow in Docker: local-dev/services). Credentials from the private
# local-dev/.env.services; without it the backend uses the shared server in appsettings.json.
if [ -f "$HERE/.env.services" ]; then
  set -a; . "$HERE/.env.services"; set +a
  export Arango__serverUrl="http://127.0.0.1:8529/" Arango__dbName="ValuePulse" Arango__username="root" Arango__password="$ARANGO_ROOT_PASSWORD"
  export Qdrant__Host="127.0.0.1" Qdrant__Port="6333" Qdrant__ApiKey="$QDRANT_API_KEY" Qdrant__Https="false"
  export SqlGlot__BaseUrl="http://127.0.0.1:8000"
  export Airflow__BaseUrl="http://127.0.0.1:8080/api/v1" Airflow__Username="airflow" Airflow__Password="$AIRFLOW_ADMIN_PASSWORD"
fi

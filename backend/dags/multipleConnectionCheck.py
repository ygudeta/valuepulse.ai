from airflow import DAG
from airflow.decorators import task
from airflow.providers.http.operators.http import SimpleHttpOperator
from airflow.operators.python import ShortCircuitOperator
from airflow.sensors.http_sensor import HttpSensor
from airflow.models import Variable
from airflow.utils.dates import days_ago
from datetime import timedelta
import json

default_args = {
    'owner': 'airflow',
    'retries': 1,
    'retry_delay': timedelta(minutes=2),
}

with DAG(
    dag_id='daily_connection_check_dag',
    default_args=default_args,
    start_date=days_ago(1),
    schedule_interval='@daily',
    #schedule_interval='*/20 * * * *',
    catchup=False,
    tags=['daily', 'connection', 'check'],
) as dag:

    # Task 1: Short-circuit if daily check is disabled
    def should_run_daily_callable():
        enabled = Variable.get("daily_check_enabled", default_var="false") == "true"
        print(f"daily_check_enabled is {enabled}")
        return enabled

    run_check = ShortCircuitOperator(
        task_id="should_run_daily",
        python_callable=should_run_daily_callable,
    )

    # Task 2: Fetch connection IDs from Airflow Variable
    @task
    def get_connection_ids():
        ids = Variable.get("daily_connection_ids", default_var="[]", deserialize_json=True)
        print(f"✅ Found connection IDs: {ids}")
        return ids

    connection_ids = get_connection_ids()

    # Task 3: Short-circuit if no connection IDs
    def should_run_with_ids_callable(ids):
        if not ids:
            print("🛑 No connection IDs found. Skipping tasks.")
            return False
        return True

    should_run_with_ids = ShortCircuitOperator(
        task_id="should_run_with_ids",
        python_callable=should_run_with_ids_callable,
        op_args=[connection_ids],
    )

    # Task 4: Format HTTP payloads
    @task
    def format_payloads(ids: list):
        return [json.dumps({"connectionId": cid}) for cid in ids]


    payloads = format_payloads(connection_ids)

    # Task 5: Trigger external Hangfire jobs
    trigger_jobs = SimpleHttpOperator.partial(
        task_id='trigger_check_job',
        http_conn_id='hangfire_api',
        endpoint='api/Jobs/check-connection-job',
        method='POST',
        headers={"Content-Type": "application/json"},
        response_check=lambda r: r.status_code == 200,
        log_response=True,
        do_xcom_push=True,
    ).expand(data=payloads)

    # Task 6: Extract job IDs from response
    @task
    def extract_job_id(response_text: str):
        response_json = json.loads(response_text)
        job_id = response_json.get("jobId")
        if not job_id:
            raise ValueError("Missing jobId in response")
        return job_id

    job_ids = extract_job_id.expand(response_text=trigger_jobs.output)

    # Task 7: Build status endpoints
    @task
    def build_status_endpoints(ids: list):
        return [f"api/Jobs/status/{jid}" for jid in ids]

    status_endpoints = build_status_endpoints(job_ids)

    # Task 8: Wait for job completion via polling
    wait_for_completion = HttpSensor.partial(
        task_id='wait_for_completion',
        http_conn_id='hangfire_api',
        method='GET',
        headers={"Content-Type": "application/json"},
        poke_interval=30,
        timeout=3600,
        mode='poke',
        response_check=lambda response: (
            response.json().get("isFinalState") is True and
            response.json().get("status") in ["Completed", "Completed_Success", "Completed_Failed"]
        ),
    ).expand(endpoint=status_endpoints)

    # DAG execution flow
    run_check >> connection_ids >> should_run_with_ids >> payloads >> trigger_jobs >> job_ids >> status_endpoints >> wait_for_completion

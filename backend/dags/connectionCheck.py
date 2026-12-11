from airflow import DAG
from airflow.providers.http.operators.http import SimpleHttpOperator
from airflow.providers.http.sensors.http import HttpSensor
from airflow.utils.dates import days_ago
from airflow.operators.python import PythonOperator
from datetime import timedelta
import json

default_args = {
    'owner': 'airflow',
    'retries': 1,
    'retry_delay': timedelta(minutes=2),
}

with DAG(
    dag_id='check_connection_dag',
    default_args=default_args,
    start_date=days_ago(1),
    schedule_interval=None,
    catchup=False,
    tags=['connection', 'healthcheck'],
) as dag:

    # 1. Log the passed connectionId from nested conf
    def log_conf(**kwargs):
        conn_id = kwargs['dag_run'].conf.get("conf", {}).get("connectionId")
        print(f"🔧 DAG triggered with connectionId: {conn_id}")

    log_conf_task = PythonOperator(
        task_id='log_conf',
        python_callable=log_conf,
    )

    # 2. Trigger Hangfire job to check connection health 

    trigger_job = SimpleHttpOperator(
        task_id='trigger_check_job',
        http_conn_id='hangfire_api',
        endpoint='api/Jobs/check-connection-job',
        method='POST',
        headers={"Content-Type": "application/json"},
        data='{"connectionId": "{{ dag_run.conf["connectionId"] }}"}',
        response_check=lambda response: response.status_code == 200,
        log_response=True,
        do_xcom_push=True,
    )


    # 3. Extract Job ID and push status endpoint
    def extract_job_id(**kwargs):
        response_text = kwargs['ti'].xcom_pull(task_ids='trigger_check_job')
        response_json = json.loads(response_text)
        job_id = response_json.get("jobId")
        if not job_id:
            raise ValueError("JobId not found in trigger response")
        status_endpoint = f"api/Jobs/status/{job_id}"
        kwargs['ti'].xcom_push(key='status_endpoint', value=status_endpoint)
        return job_id

    extract_job_id_task = PythonOperator(
        task_id='extract_job_id',
        python_callable=extract_job_id,
    )

    # 4. Poll Hangfire for job completion
    wait_for_completion = HttpSensor(
        task_id='wait_for_completion',
        http_conn_id='hangfire_api',
        method='GET',
        headers={"Content-Type": "application/json"},
        poke_interval=30,
        timeout=3600,
        mode='poke',
        endpoint="{{ ti.xcom_pull(task_ids='extract_job_id', key='status_endpoint') }}",
        response_check=lambda response: (
            response.json().get("isFinalState") is True and
            response.json().get("status") in ["Completed", "Completed_Success", "Completed_Failed"]
        ),
    )

    log_conf_task >> trigger_job >> extract_job_id_task >> wait_for_completion

# File: trigger_connection_check_dag.py

from airflow import DAG
from airflow.operators.python import PythonOperator
from airflow.models import Variable
from airflow.utils.dates import days_ago
from datetime import timedelta

default_args = {
    'owner': 'airflow',
    'retries': 1,
    'retry_delay': timedelta(minutes=1),
}

def store_connection_ids(**kwargs):
    conf = kwargs['dag_run'].conf or {}
    ids = conf.get("connectionIds")

    if not ids or not isinstance(ids, list):
        raise ValueError("connectionIds must be a non-empty list")

    # Store connection IDs
    Variable.set("daily_connection_ids", ids, serialize_json=True)

    # Enable the daily DAG
    Variable.set("daily_check_enabled", "true")

    print(f"✅ Stored connection IDs: {ids} and enabled daily DAG")

with DAG(
    dag_id='trigger_connection_check_dag',
    default_args=default_args,
    start_date=days_ago(1),
    schedule_interval=None,  # Manual trigger only
    catchup=False,
    tags=['manual', 'trigger'],
) as dag:

    store_ids = PythonOperator(
        task_id='store_connection_ids',
        python_callable=store_connection_ids,
    )

from fastapi import FastAPI, HTTPException
from pydantic import BaseModel
import requests
import uuid
import os

# Configuration
AIRFLOW_BASE_URL = os.getenv("AIRFLOW_BASE_URL", "http://localhost:8080/api/v1")
AIRFLOW_DAG_ID = os.getenv("AIRFLOW_DAG_ID", "dotnet_metadata_job")
AIRFLOW_USERNAME = os.getenv("AIRFLOW_USERNAME", "airflow")
AIRFLOW_PASSWORD = os.getenv("AIRFLOW_PASSWORD", "airflow")

app = FastAPI()

class MetadataJobRequest(BaseModel):
    connectionString: str
    targetDatabase: str

@app.post("/trigger-airflow-job")
def trigger_airflow_job(request: MetadataJobRequest):
    run_id = f"metadata-run-{uuid.uuid4()}"
    
    payload = {
        "conf": {
            "connectionString": request.connectionString,
            "targetDatabase": request.targetDatabase
        },
        "dag_run_id": run_id
    }

    url = f"{AIRFLOW_BASE_URL}/dags/{AIRFLOW_DAG_ID}/dagRuns"

    response = requests.post(
        url,
        json=payload,
        auth=(AIRFLOW_USERNAME, AIRFLOW_PASSWORD)
    )

    if response.status_code != 200:
        raise HTTPException(status_code=500, detail=f"Failed to trigger DAG: {response.text}")

    return {
        "message": "DAG triggered successfully",
        "dag_run_id": run_id
    }

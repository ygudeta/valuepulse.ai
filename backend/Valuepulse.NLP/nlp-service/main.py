from fastapi import FastAPI
from app.api import endpoints
from app.knowledge_base.persistence import hydrate_cache_on_startup

app = FastAPI(
    title="Enterprise Search NLP Service",
    description="A microservice to parse natural language queries into structured search objects.",
    version="1.0.0"
)

@app.on_event("startup")
def on_startup():
    print("INFO: Application starting up. Hydrating knowledge base from persistent storage.")
    hydrate_cache_on_startup()

app.include_router(endpoints.router, prefix="/v1")

@app.get("/health", tags=["Monitoring"])
def health_check():
    return {"status": "ok"}
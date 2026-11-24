import os
from pathlib import Path
from dotenv import load_dotenv
from app.core.nlp_manager import get_nlp_pipeline_for_tenant

load_dotenv()

KNOWLEDGE_BASE_DIR = Path(os.getenv("KNOWLEDGE_BASE_DIR", "/var/data/nlp-kb"))

def hydrate_cache_on_startup():
    if not KNOWLEDGE_BASE_DIR.exists():
        print("INFO: Knowledge base directory does not exist. Nothing to hydrate.")
        return

    rule_files = KNOWLEDGE_BASE_DIR.glob("*_rules.json")
    tenant_count = 0
    for rule_file in rule_files:
        tenant_id = rule_file.name.replace("_rules.json", "")
        if tenant_id:
            try:
                print(f"HYDRATING: Pre-loading NLP pipeline for tenant '{tenant_id}'...")
                get_nlp_pipeline_for_tenant(tenant_id)
                tenant_count += 1
            except Exception as e:
                print(f"ERROR: Failed to hydrate cache for tenant '{tenant_id}'. Error: {e}")
    
    print(f"SUCCESS: Hydration complete. Pre-loaded {tenant_count} tenant(s) into the cache.")

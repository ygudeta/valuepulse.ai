import spacy
import json
import os
from pathlib import Path
from spacy.language import Language
from functools import lru_cache
from dotenv import load_dotenv

load_dotenv()

KNOWLEDGE_BASE_DIR = Path(os.getenv("KNOWLEDGE_BASE_DIR", "/var/data/nlp-kb"))

def _load_tenant_rules(tenant_id: str) -> list:
    rule_file = KNOWLEDGE_BASE_DIR / f"{tenant_id}_rules.json"
    if not rule_file.exists():
        raise FileNotFoundError(f"Rule file for tenant '{tenant_id}' does not exist.")
    with open(rule_file, "r") as f:
        return json.load(f)

@lru_cache(maxsize=128)
def get_nlp_pipeline_for_tenant(tenant_id: str) -> Language:
    print(f"INFO: Initializing or retrieving cached NLP pipeline for tenant: {tenant_id}")
    nlp = spacy.load("en_core_web_sm")
    ruler = nlp.add_pipe("entity_ruler")
    
    try:
        patterns = _load_tenant_rules(tenant_id)
        ruler.add_patterns(patterns)
    except FileNotFoundError as e:
        print(f"ERROR: {e}")
        # Return a pipeline with no rules if the file is missing
    except json.JSONDecodeError as e:
        print(f"ERROR: Could not parse rule file for tenant '{tenant_id}': {e}")
    
    return nlp

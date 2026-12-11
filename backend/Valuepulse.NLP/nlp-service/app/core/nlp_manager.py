import spacy
import json
import os
import re
from pathlib import Path
from spacy.language import Language
from functools import lru_cache
from dotenv import load_dotenv

load_dotenv()

KNOWLEDGE_BASE_DIR = Path(os.getenv("KNOWLEDGE_BASE_DIR", "/var/data/nlp-kb"))

_TENANT_ID = re.compile(r"[A-Za-z0-9_-]{1,128}")


def _tenant_rule_file(tenant_id: str) -> Path:
    """The tenant's rule file inside KNOWLEDGE_BASE_DIR; a tenant id that isn't a plain name (path separators, "..")
    or a path that would resolve outside the knowledge base is treated as a missing file."""
    if not isinstance(tenant_id, str) or not _TENANT_ID.fullmatch(tenant_id):
        raise FileNotFoundError("Rule file for tenant does not exist (invalid tenant id).")
    base = os.path.realpath(KNOWLEDGE_BASE_DIR)
    rule_file = os.path.realpath(os.path.join(base, f"{tenant_id}_rules.json"))
    if not rule_file.startswith(base + os.sep):
        raise FileNotFoundError("Rule file for tenant does not exist (outside the knowledge base).")
    return Path(rule_file)


def _load_tenant_rules(tenant_id: str) -> list:
    rule_file = _tenant_rule_file(tenant_id)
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

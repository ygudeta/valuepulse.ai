# app/knowledge_base/updater.py

import json
import os
import re
from pathlib import Path
from dotenv import load_dotenv
from app.core.dotnet_api_client import DotNetApiClient

load_dotenv()

KNOWLEDGE_BASE_DIR = Path(os.getenv("KNOWLEDGE_BASE_DIR", "./kb_data"))

# Linguistically robust static rules for common terms.
STATIC_RULES = [
    # Asset Types
    {"label": "ASSET_TYPE", "pattern": [{"LEMMA": {"IN": ["table", "dataset"]}}]},
    {"label": "ASSET_TYPE", "pattern": [{"LEMMA": {"IN": ["column", "field", "attribute"]}}]},
    {"label": "ASSET_TYPE", "pattern": [{"LEMMA": "schema"}]},
    {"label": "ASSET_TYPE", "pattern": [{"LEMMA": "database"}]},
    
    # Concepts
    {"label": "CONCEPT", "pattern": [{"LOWER": "pii"}]},
    {"label": "CONCEPT", "pattern": [{"LEMMA": {"IN": ["violation", "issue", "problem", "error"]}}]},
    {"label": "CONCEPT", "pattern": [{"LEMMA": {"IN": ["rule", "check"]}}]},
    {"label": "CONCEPT", "pattern": [{"LEMMA": {"IN": ["quality", "dq"]}}]},
    {"label": "CONCEPT", "pattern": [{"LEMMA": {"IN": ["profile", "statistic"]}}]},
    
    # Actions/Intents - Expanded for a data catalog platform
    {"label": "ACTION", "pattern": [{"LEMMA": {"IN": [
        "show", "find", "get", "list", "display", "search", "tell", "describe", "what", "which",
        "profile", "analyze", "validate", "check", "run", "stats",
        "own", "steward", "lineage", "trace", "who", "where"
    ]}}]},
]

# Defines which properties from the metadata to extract for rule generation.
ENTITY_MAP = {
    "Database": {"Name": "DATABASE_NAME", "Type": "DATABASE_TYPE"},
    # --- MODIFICATION #1: Use 'FullName' to create unambiguous rules for tables. ---
    "Table": {"FullName": "TABLE_NAME", "Type": "TABLE_TYPE", "Comment": "COMMENT_TEXT"},
    "Column": {"Name": "COLUMN_NAME", "DataType": "COLUMN_DATATYPE", "BusinessRole": "BUSINESS_ROLE", "Sensitivity": "SENSITIVITY_TYPE", "Description": "DESCRIPTION_TEXT", "Comment": "COMMENT_TEXT"},
    "DQRule": {"Name": "DQ_RULE_NAME", "Category": "DQ_CATEGORY"},
    "DQViolation": {"ViolationType": "DQ_VIOLATION_TYPE", "Severity": "DQ_SEVERITY", "Status": "DQ_STATUS"}
}


def create_structured_patterns(text: str, label: str) -> list[dict]:
    """
    Generates structured spaCy patterns for an entity name from the database.
    
    This function contains critical logic to prevent ambiguity:
    - For single-word, ambiguous names (e.g., "users", "sales"), it ONLY creates a 
      contextual pattern (e.g., "users table"). This prevents the system from
      incorrectly tagging the word "users" in any sentence.
    - For multi-word, less ambiguous names (e.g., "customer_orders"), it creates
      both a standalone pattern ("customer orders") and a contextual one.
    """
    if not text or not isinstance(text, str):
        return []

    # The 'text' is now the fully qualified name, which serves as the perfect canonical ID.
    canonical_id = text
    patterns = []
    seen_pattern_strings = set()

    def add_pattern(p_list: list, p_id: str, p_label: str):
        p_obj = {"label": p_label, "pattern": p_list, "id": p_id}
        p_str = json.dumps(p_obj)
        if p_str not in seen_pattern_strings:
            patterns.append(p_obj)
            seen_pattern_strings.add(p_str)

    # --- MODIFICATION #2: Add '.' to the regex to correctly split fully qualified names. ---
    # This will turn 'finance.reporting.quarterly_revenue' into ['finance', 'reporting', 'quarterly', 'revenue']
    words = [w.lower() for w in re.split(r'[_ \.-]|(?<=[a-z])(?=[A-Z0-9])', text) if w]
    if not words:
        return []

    base_pattern = [{"LOWER": word} for word in words]
    # We can be less strict about ambiguity now since FQNs are inherently less ambiguous.
    is_ambiguous_term = len(words) == 1
    
    if label in ["TABLE_NAME", "COLUMN_NAME", "SCHEMA_NAME", "DATABASE_NAME"]:
        asset_type_lemma = label.split('_')[0].lower()
        
        # Always create the contextual pattern, as it's the safest and most reliable.
        # This will match phrases like "quarterly revenue table" or "finance reporting quarterly revenue table".
        contextual_pattern = base_pattern + [{"LEMMA": asset_type_lemma}]
        add_pattern(contextual_pattern, canonical_id, label)
        
        # ONLY create a standalone pattern if the name is NOT ambiguous (i.e., has multiple words).
        if not is_ambiguous_term:
            add_pattern(base_pattern, canonical_id, label)
            
    else:
        # For other entity types that are typically less ambiguous (e.g., DQ rule names),
        # a simple pattern is usually fine.
        add_pattern(base_pattern, canonical_id, label)

    return patterns


def update_knowledge_base_for_tenant(tenant_id: str):
    """
    Fetches all metadata for a tenant and generates the complete spaCy EntityRuler pattern file.
    """
    print(f"BACKGROUND_TASK: Starting metadata fetch for tenant: {tenant_id}")
    api_client = DotNetApiClient()
    all_vertices = api_client.get_all_metadata_for_tenant(tenant_id)
    
    final_patterns = list(STATIC_RULES)
    seen_patterns = {json.dumps(p) for p in final_patterns}

    for vertex in all_vertices:
        for entity_key, property_map in ENTITY_MAP.items():
            if props := vertex.get(entity_key):
                for prop_name, label in property_map.items():
                    value = props.get(prop_name)
                    # Generate ambiguity-aware, structured patterns for each metadata value.
                    for p_obj in create_structured_patterns(value, label):
                        p_str = json.dumps(p_obj)
                        if p_str not in seen_patterns:
                            final_patterns.append(p_obj)
                            seen_patterns.add(p_str)

    output_file = KNOWLEDGE_BASE_DIR / f"{tenant_id}_rules.json"
    temp_file = output_file.with_suffix(".tmp")
    output_file.parent.mkdir(parents=True, exist_ok=True)
    
    with open(temp_file, 'w', encoding='utf-8') as f:
        json.dump(final_patterns, f, indent=2)
        
    temp_file.rename(output_file)
    print(f"BACKGROUND_TASK: Successfully updated KB for {tenant_id}. Found {len(final_patterns)} patterns.")
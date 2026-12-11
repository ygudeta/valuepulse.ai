# app/api/endpoints.py

import re
import json
import logging
from typing import List, Optional
from fastapi import APIRouter, BackgroundTasks, HTTPException
from pydantic import BaseModel, Field
from spacy.tokens import Doc, Span
from spacy.pipeline import EntityRuler

from app.models.api_models import StructuredNlpResponse, Entity, ConditionFilter, RelatedCondition
from app.core.nlp_manager import get_nlp_pipeline_for_tenant
from app.knowledge_base.updater import update_knowledge_base_for_tenant

# --- Logger Setup ---
logging.basicConfig(level=logging.INFO, format='%(asctime)s - %(levelname)s - [NLP-DEBUG] - %(message)s')
logger = logging.getLogger(__name__)

router = APIRouter()

# --- Pydantic Models (Correct) ---
class AugmentedNlpQueryRequest(BaseModel):
    tenant_id: str
    query: str
    candidate_tables: Optional[List[str]] = None

class NlpQueryRequest(BaseModel):
    tenant_id: str
    query: str

class RefreshTriggerRequest(BaseModel):
    tenant_id: str

# --- Mappings (Correct) ---
ENTITY_CONCEPT_MAP = {
    "DQ_VIOLATION_TYPE": "violation", "DQ_SEVERITY": "violation", "DQ_STATUS": "violation", "DQ_CATEGORY": "violation",
    "COLUMN_DATATYPE": "column", "BUSINESS_ROLE": "column", "SENSITIVITY_TYPE": "column",
    "SCHEMA_NAME": "schema", "DQ_RULE_NAME": "rule", "TABLE_TYPE": "table", "DATABASE_TYPE": "database",
}
LABEL_TO_FIELD_MAP = {
    "TABLE_NAME": "fullName", "COLUMN_NAME": "name", "SCHEMA_NAME": "schema_name",
    "DATABASE_NAME": "database_name", "DQ_SEVERITY": "severity", "SENSITIVITY_TYPE": "sensitivity",
    "TABLE_TYPE": "type", "DATABASE_TYPE": "type", "DQ_STATUS": "status",
    "BUSINESS_ROLE": "business_role", "COLUMN_DATATYPE": "data_type", "DQ_CATEGORY": "category",
}


# --- HELPER FUNCTIONS ---

def _get_pattern_text(pattern: list) -> str:
    """Converts a spaCy pattern list into a simple, normalized string."""
    texts = []
    for token in pattern:
        if "LOWER" in token: texts.append(token["LOWER"])
        elif "TEXT" in token: texts.append(token["TEXT"].lower())
        elif "LEMMA" in token: texts.append(token["LEMMA"])
    return " ".join(texts)

def _build_structured_response_from_doc(doc: Doc) -> StructuredNlpResponse:
    """Builds the final response, trusting that kb_id is now correctly populated."""
    logger.info("--- (BUILD RESPONSE) Starting to build final response ---")
    ent_data_for_log = [{'text': ent.text, 'label': ent.label_, 'kb_id': ent.kb_id_} for ent in doc.ents]
    logger.info(f"(BUILD RESPONSE) Processing {len(doc.ents)} final entities from Doc object: {json.dumps(ent_data_for_log, indent=2)}")

    asset_ents = [ent for ent in doc.ents if ent.label_ == "ASSET_TYPE"]
    if not asset_ents: raise HTTPException(status_code=400, detail="Could not determine a primary asset type.")

    target_asset_ent = asset_ents[0]
    target_asset = target_asset_ent.text.rstrip('s').lower()
    
    target_filters, related_conditions, resolved_entities = [], {}, []
    for ent in doc.ents:
        value = ent.kb_id_ if ent.kb_id_ else ent.text
        if ent.kb_id_: logger.info(f"  (RESOLVE) Entity '{ent.text}' resolved to canonical ID from kb_id: '{ent.kb_id_}'")
        resolved_entities.append({"ent": ent, "value": value})
    
    for item in resolved_entities:
        ent, value = item["ent"], item["value"]
        if ent.label_ in ("ACTION", "ASSET_TYPE"): continue
        field_name = LABEL_TO_FIELD_MAP.get(ent.label_, "name")
        concept = ENTITY_CONCEPT_MAP.get(ent.label_, ent.label_.split('_')[0].lower())
        if concept == target_asset:
            target_filters.append(ConditionFilter(field=field_name, operator="eq", value=value))
        else:
            if concept not in related_conditions: related_conditions[concept] = RelatedCondition(entity_type=concept, filters=[])
            related_conditions[concept].filters.append(ConditionFilter(field=field_name, operator="eq", value=value))
    
    raw_entities = [Entity(text=item["ent"].text, label=item["ent"].label_, value=item["value"]) for item in resolved_entities]
    intent = next((ent.lemma_ for ent in doc.ents if ent.label_ == "ACTION"), "find") + "_assets"
    final_response = StructuredNlpResponse(intent=intent, target_asset=target_asset, target_filters=target_filters, related_conditions=list(related_conditions.values()), raw_entities=raw_entities)
    logger.info(f"--- (BUILD RESPONSE) Final StructuredNlpResponse --- \n{final_response.model_dump_json(indent=2)}")
    return final_response

def create_context_patterns_for_table(table_name: str) -> list[dict]:
    # (This function is correct)
    patterns, canonical_id = [], table_name
    words = [w.lower() for w in re.split(r'[_ \.-]', table_name) if w]
    if not words: return []
    full_name_pattern = [{"LOWER": word} for word in words]
    patterns.append({"label": "TABLE_NAME", "pattern": full_name_pattern, "id": canonical_id})
    patterns.append({"label": "TABLE_NAME", "pattern": full_name_pattern + [{"LEMMA": "table"}], "id": canonical_id})
    short_name = words[-1]
    if len(words) > 1 and len(short_name) > 3:
        short_name_pattern = [{"LOWER": short_name}]
        patterns.append({"label": "TABLE_NAME", "pattern": short_name_pattern, "id": canonical_id})
        patterns.append({"label": "TABLE_NAME", "pattern": short_name_pattern + [{"LEMMA": "table"}], "id": canonical_id})
    return patterns


# --- API ENDPOINTS ---
@router.post("/query/parse", response_model=StructuredNlpResponse, summary="Original parsing endpoint")
# ... (No changes needed here)
async def parse_natural_language_query(request: NlpQueryRequest):
    nlp = get_nlp_pipeline_for_tenant(request.tenant_id)
    doc = nlp(request.query)
    return _build_structured_response_from_doc(doc)


@router.post("/query/parse-with-context", response_model=StructuredNlpResponse, summary="Parses a query using semantic candidates as context")
async def parse_augmented_query(request: AugmentedNlpQueryRequest):
    logger.info("=========================================================")
    logger.info(f"Original Query: '{request.query}'")
    processed_query = request.query.replace("_", " ").replace(".", " ")
    logger.info(f"Step 0: Processed Query for NLP: '{processed_query}'")
    
    nlp = get_nlp_pipeline_for_tenant(request.tenant_id)
    doc = nlp(processed_query)
    
    initial_ents = [{'text': ent.text, 'label': ent.label_, 'kb_id': ent.kb_id_} for ent in doc.ents]
    logger.info(f"Step 1: Entities found by BASE model (before context): {json.dumps(initial_ents, indent=2)}")

    if request.candidate_tables:
        all_context_patterns = []
        for table_name in request.candidate_tables:
            all_context_patterns.extend(create_context_patterns_for_table(table_name))
        
        if all_context_patterns:
            logger.info("Step 2: Applying temporary context ruler and manually linking IDs...")
            context_ruler = EntityRuler(nlp, overwrite_ents=True, validate=True)
            context_ruler.add_patterns(all_context_patterns)
            doc = context_ruler(doc)
            
            # --- THIS IS THE FINAL, DEFINITIVE FIX ---
            # Create a lookup map from a pattern's text to its canonical ID.
            pattern_to_id_map = {_get_pattern_text(p["pattern"]): p["id"] for p in all_context_patterns}
            logger.info(f"Step 3: Created pattern-to-ID lookup map: {json.dumps(pattern_to_id_map, indent=2)}")

            new_ents = []
            for ent in doc.ents:
                # Normalize the entity text to match the pattern text format
                normalized_ent_text = ent.text.lower()
                
                # Check if this entity was created by one of our context patterns
                if ent.label_ == "TABLE_NAME" and normalized_ent_text in pattern_to_id_map:
                    canonical_id = pattern_to_id_map[normalized_ent_text]
                    # Create a new Span with the same boundaries but with the correct kb_id
                    new_ent = Span(doc, ent.start, ent.end, label=ent.label, kb_id=canonical_id)
                    new_ents.append(new_ent)
                    logger.info(f"  -> LINKED: Matched entity '{ent.text}' to canonical ID '{canonical_id}'")
                else:
                    # This entity was not from our context ruler, so keep it as is.
                    new_ents.append(ent)
            
            # Overwrite the document's entities with our new, corrected list.
            doc.ents = new_ents
            # --- END OF FIX ---
            
            contextual_ents_log = [{'text': ent.text, 'label': ent.label_, 'kb_id': ent.kb_id_} for ent in doc.ents]
            logger.info(f"Step 4: Entities AFTER manual linking: {json.dumps(contextual_ents_log, indent=2)}")
    
    logger.info("Step 5: Building final structured response...")
    final_response = _build_structured_response_from_doc(doc)
    logger.info("==================== Request Complete ====================")
    return final_response


@router.post("/knowledge-base/refresh-trigger", status_code=202, summary="Triggers a knowledge base refresh")
# ... (No changes needed here)
async def trigger_knowledge_base_refresh(request: RefreshTriggerRequest, background_tasks: BackgroundTasks):
    background_tasks.add_task(update_knowledge_base_for_tenant, request.tenant_id)
    return {"status": "accepted", "detail": "Knowledge base refresh has been queued."}
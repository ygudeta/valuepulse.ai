# app/models/api_models.py

from pydantic import BaseModel, Field
from typing import List, Literal, Any, Optional

# --- Models for the NLP Query Endpoint ---

class Entity(BaseModel):
    text: str = Field(description="The original text span from the query.")
    label: str = Field(description="The type of the entity (e.g., ASSET_TYPE, TABLE_NAME).")
    value: Any = Field(description="The normalized or canonical value of the entity.")

class ConditionFilter(BaseModel):
    field: str = Field(description="The attribute or property to filter on (e.g., 'severity', 'sensitivity').")
    operator: Literal["eq", "neq", "in"] = Field(default="eq", description="The filter operator.")
    value: Any = Field(description="The value to filter against.")

class RelatedCondition(BaseModel):
    entity_type: str = Field(description="The type of related entity (e.g., 'violation', 'column').")
    filters: List[ConditionFilter] = Field(description="A list of filters that apply to this related entity.")

class StructuredNlpResponse(BaseModel):
    intent: str = Field(default="find_assets", description="The primary user intent.")
    target_asset: str = Field(description="The main asset type the user is asking for (e.g., 'table', 'column').")
    target_filters: List[ConditionFilter] = Field(description="Direct filters on the main asset (e.g., name).")
    related_conditions: List[RelatedCondition] = Field(description="Conditions on entities related to the main asset.")
    raw_entities: List[Entity] = Field(description="A raw list of all recognized entities for debugging.")

class NlpQueryRequest(BaseModel):
    tenant_id: str = Field(..., description="The unique identifier for the tenant.")
    query: str = Field(..., description="The raw natural language query from the user.")

# --- Model for the Refresh Trigger Endpoint ---
class RefreshTriggerRequest(BaseModel):
    tenant_id: str = Field(..., description="The unique identifier for the tenant.")
    database_id: Optional[str] = Field(None, description="The ArangoDB _id of the DatabaseVertex that was updated.")
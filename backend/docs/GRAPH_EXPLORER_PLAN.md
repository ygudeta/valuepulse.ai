# Graph Explorer API — Phase 6.5

> Ontology-driven data exploration layer.
> Build document for ValuePulse.Backend — `.NET 9 / C#`, `ArangoDB`, `OpenAI`, `ASP.NET Core`.
> Last updated: June 2026.

---

## 1. Goal

Build API endpoints that let users visually explore **real data** through the lens of the ontology graph. The ontology defines the **shape** (concepts, relationships, FK mappings), and the Graph Explorer populates that shape with **actual data instances** from the physical database. Users click concepts to load data, click data instances to traverse relationships, and ask natural-language questions that the backend resolves through the full SqlAgent pipeline.

### Key Principle

> The ontology is the map. The data is the territory. The Graph Explorer lets users navigate the territory using the map.

### What Exists (unchanged)

- `GET /products/{id}/ontology` — returns concept graph (OntologyResponseDto) for existing UI
- `ConceptResolutionTool` — maps NL terms to ontology concepts via LLM
- `OntologyTraversalTool` — AQL graph traversal from concepts, returns related concepts + paths + mapped table IDs
- `ArangoGraphService.TraverseOntologyAsync(conceptIds, minHops, maxHops)` — returns `List<OntologyTraversalResult>`
- `SemanticModelMapper.ToSemanticModelYaml()` — converts scoped semantic views to YAML for SQL generation
- `SqlAgent` pipeline: resolve → traverse → scope → YAML → SQL → execute

### What We Build

4 new endpoints on `SemanticViewController`:

| # | Route | Method | Purpose |
|---|-------|--------|---------|
| 1 | `/products/{id}/ontology/graph` | GET | Full concept graph for initial render |
| 2 | `/products/{id}/ontology/graph/traverse` | POST | Click-to-load data instances or connected instances |
| 3 | `/products/{id}/ontology/graph/query` | POST | NL query → full pipeline → graph path + SQL + results |
| 4 | `/products/{id}/ontology/graph/concept/{conceptKey}` | GET | Full concept detail for side panel |

---

## 2. Architecture Overview

```
Frontend (Graph Explorer UI)
    │
    ├── Initial load: GET /products/{id}/ontology/graph
    │     Returns concept graph with extended metadata
    │
    ├── Click concept node: POST /products/{id}/ontology/graph/traverse
    │     conceptId → SQL: SELECT top_attrs FROM mapped_table LIMIT 10
    │     Returns: data instance nodes + edges + pagination
    │
    ├── Click data instance: POST /products/{id}/ontology/graph/traverse
    │     instanceKey + conceptId → find connected concepts via ontology
    │     → SQL: SELECT * FROM related_table WHERE fk = instanceKey LIMIT 10
    │     Returns: connected data nodes + edges
    │
    ├── NL query: POST /products/{id}/ontology/graph/query
    │     NL → ConceptResolution → Traversal → Scope → YAML → SQL → Execute
    │     Returns: data nodes/edges for graph redrawing + SQL + results table
    │
    └── Click concept for detail: GET /products/{id}/ontology/graph/concept/{key}
          Returns: full concept metadata + properties + relationships
                   + mapped tables + constraints + sample rows
```

### Data Flow: Click Concept → Load Instances

```
User clicks "Customer" concept node
    │
    ▼
POST /products/{id}/ontology/graph/traverse
    { conceptId: "OntologyConcept/abc123", limit: 10 }
    │
    ▼
OntologyGraphExplorerService.TraverseConceptAsync()
    ├── Load OntologyConceptVertex (label="Customer", mappedTableIds=["Table/CUSTOMER"])
    ├── Load DatatypeProperties for this concept (name, segment, nation)
    ├── Identify PK column from semantic view
    ├── Build SQL: SELECT c_custkey, c_name, c_segment, c_nation FROM CUSTOMER LIMIT 10
    ├── Execute via repository
    ├── Also get COUNT(*) for totalCount
    └── Return DataNodeDto[] + pagination
```

### Data Flow: Click Data Instance → Traverse Connections

```
User clicks "Customer#000000001" data node
    │
    ▼
POST /products/{id}/ontology/graph/traverse
    { conceptId: "OntologyConcept/abc123", instanceKey: "1", limit: 10 }
    │
    ▼
OntologyGraphExplorerService.TraverseInstanceAsync()
    ├── Find outgoing ObjectProperties: Customer ──PLACES──→ Order
    ├── Find FK column from semantic view relationships: c_custkey → o_custkey
    ├── Build SQL: SELECT o_orderkey, o_orderdate, o_totalprice, o_status
    │               FROM ORDERS WHERE o_custkey = '1' LIMIT 10
    ├── Execute via repository
    └── Return Order data nodes + PLACES edges
```

### Data Flow: Natural Language Query

```
User types: "Which suppliers have the highest revenue in APAC?"
    │
    ▼
POST /products/{id}/ontology/graph/query
    { query: "Which suppliers have the highest revenue in APAC?" }
    │
    ▼
OntologyGraphExplorerService.QueryAsync()
    ├── Step 1: ConceptResolutionTool.ResolveAsync()
    │     "supplier" → OntologyConcept "Supplier"
    │     "APAC" → OntologyConcept "Region"
    │
    ├── Step 2: OntologyTraversalTool.ExecuteAsync()
    │     Region ──CONTAINS──→ Country ──LOCATION_OF──→ Supplier
    │     Supplier ──SUPPLIES──→ OrderLine
    │     Scoped tables: REGION, NATION, SUPPLIER, LINEITEM
    │
    ├── Step 3: Scope SemanticViews (same logic as SqlAgent)
    │
    ├── Step 4: SemanticModelMapper.ToSemanticModelYaml()
    │
    ├── Step 5: SqlGenerationTool → LLM → SQL
    │
    ├── Step 6: SqlExecutionTool → execute → results
    │
    └── Return: dataNodes + dataEdges (for graph redrawing) + sql + results (for table) + conceptPath (structure)
```

---

## 3. API Endpoints — Full Contract

### 3.1 GET /products/{id}/ontology/graph

**Purpose:** Return the full concept/edge graph for initial render. Extended version of the existing ontology model with IRI, DatatypeProperties, and instance counts.

**Request:**

```
GET /products/{id}/ontology/graph
```

**Response:** `OntologyGraphResponseDto` — see Section 5 for full shape.

**Implementation:**

1. `ArangoGraphService.GetOntologyConceptsByProductIdAsync(productId)` → all concepts
2. `ArangoGraphService.GetOntologyPropertiesByProductIdAsync(productId)` → all properties
3. Filter `DatatypeProperty` nodes per concept by `DomainIri` match
4. Build edges from `ObjectProperty` nodes (DomainIri → RangeIri)
5. Enrich with instance counts from `TableStatsVertex.EstimatedRowCount` via `MAPS_TO` edges
6. Map to `OntologyGraphResponseDto`

---

### 3.2 POST /products/{id}/ontology/graph/traverse

**Purpose:** Click-to-load endpoint. Two modes:

- **Mode A** (`instanceKey` is null): Load data instances for a concept.
- **Mode B** (`instanceKey` provided): Load connected instances for a specific data node.

**Request:** `GraphTraverseRequest`

```json
{
  "conceptId": "OntologyConcept/abc123",
  "instanceKey": null,
  "limit": 10
}
```

**Response:** `GraphTraverseResponseDto` — see Section 5 for full shape.

**Implementation — Mode A (load concept instances):**

1. Load `OntologyConceptVertex` by `conceptId`
2. Load `DatatypeProperty` nodes for this concept (top 5 attributes)
3. Find PK column from semantic view or physical metadata
4. Build SQL: `SELECT pk_col, attr1, attr2, ... FROM table LIMIT @limit`
5. Build count SQL: `SELECT COUNT(*) FROM table`
6. Execute via repository
7. Map rows → `DataNodeDto[]`
8. Return with pagination

**Implementation — Mode B (load connected instances):**

1. Load `OntologyConceptVertex` by `conceptId`
2. Find outgoing `OBJECT_PROPERTY` edges → connected concepts
3. For each connected concept:
   - Find FK join column from semantic view `Relationships`
   - Build SQL: `SELECT pk, attrs FROM related_table WHERE fk_col = @instanceKey LIMIT @limit`
   - Execute via repository
4. Build `DataNodeDto[]` + `DataEdgeDto[]`
5. Return with pagination

---

### 3.3 POST /products/{id}/ontology/graph/query

**Purpose:** Natural language query endpoint. Full end-to-end pipeline. Returns **data nodes + edges** for the UI to redraw the graph with actual data instances, AND a **results table** for the companion panel. The concept path shapes the graph structure; the SQL results fill the table.

**UI behavior:** The concept graph is replaced/redrawn with actual data instance nodes (real suppliers, countries, regions) connected by ontology-shaped edges. A table panel beside the graph shows the SQL results. The user sees their answer as both a graph AND a table.

**Request:** `GraphQueryRequest`

```json
{
  "query": "Which suppliers have the highest revenue in the APAC region?"
}
```

**Response:** `GraphQueryResponseDto` — see Section 5 for full shape.

**Implementation:**

1. Load product context: ontology concepts + semantic views + datasets
2. `ConceptResolutionTool.ResolveAsync(query, ontologyConcepts)` → resolved concepts
3. `OntologyTraversalTool.ExecuteAsync({concept_ids, max_hops: 3}, context)` → traversal results with paths
4. Scope `SemanticViews` to traversed table IDs (same logic as `SqlAgent`)
5. `SemanticModelMapper.ToSemanticModelYaml()` → YAML schema context
6. `SqlGenerationTool` → LLM → SQL
7. `SqlExecutionTool` → execute → results (table data)
8. Build `conceptPath` from traversal results (shapes the graph structure)
9. Build `DataNodeDto[]` + `DataEdgeDto[]` from SQL results: each result row becomes a data node, FK values become edges connecting them back through the concept path
10. Return `GraphQueryResponseDto` with both graph data and table data

**Note:** This replicates the `SqlAgent` pipeline steps (not calling SqlAgent directly) so we can capture intermediate state for the graph visualization.

---

### 3.4 GET /products/{id}/ontology/graph/concept/{conceptKey}

**Purpose:** Return full concept detail for the side panel / detail view.

**Request:**

```
GET /products/{id}/ontology/graph/concept/{conceptKey}
```

**Response:** `ConceptDetailDto` — see Section 5 for full shape.

**Implementation:**

1. Load `OntologyConceptVertex` by key
2. Load `DatatypeProperty` nodes where `DomainIri` matches concept IRI
3. Find outgoing `OBJECT_PROPERTY` edges → target concepts
4. Find incoming `OBJECT_PROPERTY` edges → source concepts
5. Load `MAPS_TO` edges → physical table info
6. Load `VALIDATES` edges → constraints
7. Fetch 5 sample rows from physical table via SQL
8. Assemble `ConceptDetailDto`

---

## 4. New Files

| File | Project | Purpose |
|------|---------|---------|
| `Service/OntologyGraphExplorerService.cs` | ValuePulse.Backend | Orchestrates data graph exploration |
| `Service/IOntologyGraphExplorerService.cs` | ValuePulse.Backend | Interface |
| `Models/API/Semantic/OntologyGraphResponseDto.cs` | ValuePulse.Backend.Models | GET /graph response + concept/edge DTOs |
| `Models/API/Semantic/GraphTraverseRequest.cs` | ValuePulse.Backend.Models | POST /traverse request |
| `Models/API/Semantic/GraphTraverseResponseDto.cs` | ValuePulse.Backend.Models | POST /traverse response + DataNode/DataEdge DTOs |
| `Models/API/Semantic/GraphQueryRequest.cs` | ValuePulse.Backend.Models | POST /query request |
| `Models/API/Semantic/GraphQueryResponseDto.cs` | ValuePulse.Backend.Models | POST /query response |
| `Models/API/Semantic/ConceptDetailDto.cs` | ValuePulse.Backend.Models | GET /concept response |

### Modified Files

| File | Change |
|------|--------|
| `Controllers/SemanticViewController.cs` | Add 4 new endpoints, inject `IOntologyGraphExplorerService` |
| `Program.cs` | Register `IOntologyGraphExplorerService` in DI |
| `ArangoGraphService.cs` | Add helper methods for concept properties, relationships, mapped tables |

### ArangoGraphService New Methods

| Method | Purpose |
|--------|---------|
| `GetDatatypePropertiesForConceptAsync(string conceptIri)` | Load DatatypeProperty vertices where DomainIri matches |
| `GetObjectPropertiesForConceptAsync(string conceptId)` | Load outgoing OBJECT_PROPERTY edges with target concept info |
| `GetIncomingObjectPropertiesAsync(string conceptId)` | Load incoming OBJECT_PROPERTY edges with source concept info |
| `GetMappedTablesAsync(string conceptId)` | Load Table vertices connected via MAPS_TO edges |

---

## 5. DTO Definitions

### OntologyGraphResponseDto (GET /graph)

```csharp
public class OntologyGraphResponseDto
{
    [JsonPropertyName("domain")]
    public string Domain { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; }

    [JsonPropertyName("concepts")]
    public List<OntologyGraphConceptDto> Concepts { get; set; } = new();

    [JsonPropertyName("edges")]
    public List<OntologyGraphEdgeDto> Edges { get; set; } = new();
}

public class OntologyGraphConceptDto
{
    [JsonPropertyName("key")]
    public string Key { get; set; }

    [JsonPropertyName("iri")]
    public string Iri { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; }

    [JsonPropertyName("symbol")]
    public string Symbol { get; set; }

    [JsonPropertyName("color")]
    public string Color { get; set; }

    [JsonPropertyName("mappedTables")]
    public List<string> MappedTables { get; set; } = new();

    [JsonPropertyName("datatypeProperties")]
    public List<DatatypePropertyDto> DatatypeProperties { get; set; } = new();

    [JsonPropertyName("subClassOf")]
    public List<string> SubClassOf { get; set; } = new();

    [JsonPropertyName("attributeCount")]
    public int AttributeCount { get; set; }

    [JsonPropertyName("instanceCount")]
    public long? InstanceCount { get; set; }
}

public class DatatypePropertyDto
{
    [JsonPropertyName("name")]
    public string Name { get; set; }

    [JsonPropertyName("dataType")]
    public string DataType { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; }
}

public class OntologyGraphEdgeDto
{
    [JsonPropertyName("source")]
    public string Source { get; set; }

    [JsonPropertyName("target")]
    public string Target { get; set; }

    [JsonPropertyName("sourceName")]
    public string SourceName { get; set; }

    [JsonPropertyName("targetName")]
    public string TargetName { get; set; }

    [JsonPropertyName("label")]
    public string Label { get; set; }

    [JsonPropertyName("inverse")]
    public string Inverse { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; }

    [JsonPropertyName("cardinality")]
    public string Cardinality { get; set; }
}
```

### GraphTraverseRequest (POST /traverse)

```csharp
public class GraphTraverseRequest
{
    [JsonPropertyName("conceptId")]
    public string ConceptId { get; set; }

    [JsonPropertyName("instanceKey")]
    public string InstanceKey { get; set; }

    [JsonPropertyName("limit")]
    public int Limit { get; set; } = 10;
}
```

### GraphTraverseResponseDto (POST /traverse)

```csharp
public class GraphTraverseResponseDto
{
    [JsonPropertyName("nodes")]
    public List<DataNodeDto> Nodes { get; set; } = new();

    [JsonPropertyName("edges")]
    public List<DataEdgeDto> Edges { get; set; } = new();

    [JsonPropertyName("pagination")]
    public GraphPaginationDto Pagination { get; set; }

    [JsonPropertyName("sourceConceptId")]
    public string SourceConceptId { get; set; }
}

public class DataNodeDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; }

    [JsonPropertyName("conceptKey")]
    public string ConceptKey { get; set; }

    [JsonPropertyName("conceptType")]
    public string ConceptType { get; set; }

    [JsonPropertyName("label")]
    public string Label { get; set; }

    [JsonPropertyName("primaryKey")]
    public PrimaryKeyDto PrimaryKey { get; set; }

    [JsonPropertyName("attributes")]
    public Dictionary<string, object> Attributes { get; set; } = new();
}

public class PrimaryKeyDto
{
    [JsonPropertyName("column")]
    public string Column { get; set; }

    [JsonPropertyName("value")]
    public object Value { get; set; }
}

public class DataEdgeDto
{
    [JsonPropertyName("source")]
    public string Source { get; set; }

    [JsonPropertyName("target")]
    public string Target { get; set; }

    [JsonPropertyName("verb")]
    public string Verb { get; set; }

    [JsonPropertyName("fkColumn")]
    public string FkColumn { get; set; }

    [JsonPropertyName("fkValue")]
    public object FkValue { get; set; }
}

public class GraphPaginationDto
{
    [JsonPropertyName("total")]
    public long Total { get; set; }

    [JsonPropertyName("returned")]
    public int Returned { get; set; }

    [JsonPropertyName("hasMore")]
    public bool HasMore { get; set; }

    [JsonPropertyName("limit")]
    public int Limit { get; set; }
}
```

### GraphQueryRequest (POST /query)

```csharp
public class GraphQueryRequest
{
    [JsonPropertyName("query")]
    public string Query { get; set; }
}
```

### GraphQueryResponseDto (POST /query)

```csharp
public class GraphQueryResponseDto
{
    [JsonPropertyName("nodes")]
    public List<DataNodeDto> Nodes { get; set; } = new();

    [JsonPropertyName("edges")]
    public List<DataEdgeDto> Edges { get; set; } = new();

    [JsonPropertyName("conceptPath")]
    public List<ConceptPathNode> ConceptPath { get; set; } = new();

    [JsonPropertyName("resolvedConcepts")]
    public List<string> ResolvedConcepts { get; set; } = new();

    [JsonPropertyName("sql")]
    public string Sql { get; set; }

    [JsonPropertyName("results")]
    public List<Dictionary<string, object>> Results { get; set; } = new();

    [JsonPropertyName("scopedViews")]
    public List<ScopedViewSummary> ScopedViews { get; set; } = new();

    [JsonPropertyName("reasoning")]
    public string Reasoning { get; set; }
}

public class ConceptPathNode
{
    [JsonPropertyName("conceptId")]
    public string ConceptId { get; set; }

    [JsonPropertyName("label")]
    public string Label { get; set; }

    [JsonPropertyName("depth")]
    public int Depth { get; set; }

    [JsonPropertyName("viaEdge")]
    public string ViaEdge { get; set; }
}

public class ScopedViewSummary
{
    [JsonPropertyName("tableId")]
    public string TableId { get; set; }

    [JsonPropertyName("tableName")]
    public string TableName { get; set; }

    [JsonPropertyName("measureCount")]
    public int MeasureCount { get; set; }

    [JsonPropertyName("dimensionCount")]
    public int DimensionCount { get; set; }

    [JsonPropertyName("relationshipCount")]
    public int RelationshipCount { get; set; }
}
```

### ConceptDetailDto (GET /concept/{key})

```csharp
public class ConceptDetailDto
{
    [JsonPropertyName("key")]
    public string Key { get; set; }

    [JsonPropertyName("iri")]
    public string Iri { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; }

    [JsonPropertyName("color")]
    public string Color { get; set; }

    [JsonPropertyName("symbol")]
    public string Symbol { get; set; }

    [JsonPropertyName("subClassOf")]
    public List<string> SubClassOf { get; set; } = new();

    [JsonPropertyName("mappedTables")]
    public List<TableSummaryDto> MappedTables { get; set; } = new();

    [JsonPropertyName("datatypeProperties")]
    public List<DatatypePropertyDetailDto> DatatypeProperties { get; set; } = new();

    [JsonPropertyName("outgoingRelationships")]
    public List<RelationshipDetailDto> OutgoingRelationships { get; set; } = new();

    [JsonPropertyName("incomingRelationships")]
    public List<RelationshipDetailDto> IncomingRelationships { get; set; } = new();

    [JsonPropertyName("constraints")]
    public List<ConstraintDetailDto> Constraints { get; set; } = new();

    [JsonPropertyName("sampleData")]
    public List<Dictionary<string, object>> SampleData { get; set; } = new();
}

public class TableSummaryDto
{
    [JsonPropertyName("tableId")]
    public string TableId { get; set; }

    [JsonPropertyName("tableName")]
    public string TableName { get; set; }

    [JsonPropertyName("schema")]
    public string Schema { get; set; }

    [JsonPropertyName("database")]
    public string Database { get; set; }

    [JsonPropertyName("columnCount")]
    public int ColumnCount { get; set; }

    [JsonPropertyName("estimatedRows")]
    public long? EstimatedRows { get; set; }
}

public class DatatypePropertyDetailDto
{
    [JsonPropertyName("name")]
    public string Name { get; set; }

    [JsonPropertyName("iri")]
    public string Iri { get; set; }

    [JsonPropertyName("dataType")]
    public string DataType { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; }
}

public class RelationshipDetailDto
{
    [JsonPropertyName("verb")]
    public string Verb { get; set; }

    [JsonPropertyName("targetConcept")]
    public string TargetConcept { get; set; }

    [JsonPropertyName("targetConceptId")]
    public string TargetConceptId { get; set; }

    [JsonPropertyName("cardinality")]
    public string Cardinality { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; }
}

public class ConstraintDetailDto
{
    [JsonPropertyName("property")]
    public string Property { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; }

    [JsonPropertyName("value")]
    public string Value { get; set; }

    [JsonPropertyName("severity")]
    public string Severity { get; set; }
}
```

---

## 6. OntologyGraphExplorerService Design

```csharp
public interface IOntologyGraphExplorerService
{
    Task<OntologyGraphResponseDto> GetFullGraphAsync(string productId);
    Task<GraphTraverseResponseDto> TraverseAsync(string productId, GraphTraverseRequest request);
    Task<GraphQueryResponseDto> QueryAsync(string productId, string query);
    Task<ConceptDetailDto> GetConceptDetailAsync(string productId, string conceptKey);
}
```

### Dependencies (injected)

- `ArangoGraphService` — concept/property/edge queries
- `ISemanticViewRepository` — load semantic views
- `ConceptResolutionTool` — NL concept resolution
- `OntologyTraversalTool` — graph traversal
- `ISqlGenerationTool` / equivalent — LLM SQL generation
- `ISemanticViewRepository` — semantic view loading
- `IOntologyShaclService` — load constraints
- `ILogger`

---

## 7. Constraints

- **Do NOT modify** `GET /products/{id}/ontology` endpoint or its response shape
- **Reuse** `ConceptResolutionTool`, `OntologyTraversalTool`, `SemanticModelMapper`, `SqlExecutionTool` — no duplication
- **All new endpoints** follow existing patterns in `SemanticViewController` (DI injection, error handling, response types)
- **Existing frontend ontology UI model** is the starting point — extend it, don't replace it

---

## 8. UI Interaction Summary

| User Action | Endpoint Called | What UI Renders |
|-------------|----------------|-----------------|
| Page load | `GET /ontology/graph` | Full concept graph: typed/color-coded nodes, labeled edges. Tooltips: description + attribute count + instance count. |
| Click concept node | `POST /ontology/graph/traverse` (no instanceKey) | Data instance nodes appear around/under the concept. Each shows label + top attributes. "Load more" if `hasMore=true`. |
| Click data instance node | `POST /ontology/graph/traverse` (with instanceKey) | Connected data instances appear with edges labeled with the ontology verb. Graph expands outward. |
| Type NL query | `POST /ontology/graph/query` | Graph redraws with data instance nodes (real suppliers, countries) connected by ontology edges. Table panel shows SQL + tabular results. Concept path visible in graph structure. |
| Right-click / long-press concept | `GET /ontology/graph/concept/{key}` | Side panel: description, attributes, relationships, mapped tables, constraints, sample data rows. |

---

## 9. Acceptance Criteria

- [ ] `GET /products/{id}/ontology/graph` returns concepts with IRI, DatatypeProperties, instance counts, edges
- [ ] `POST /products/{id}/ontology/graph/traverse` with conceptId only → data instance nodes with top attributes, paginated at 10
- [ ] `POST /products/{id}/ontology/graph/traverse` with conceptId + instanceKey → connected data instances via FK
- [ ] `POST /products/{id}/ontology/graph/query` resolves NL → data nodes/edges for graph + SQL + results table end-to-end
- [ ] `GET /products/{id}/ontology/graph/concept/{key}` returns full detail with properties, relationships, constraints, sample data
- [ ] Existing `GET /products/{id}/ontology` endpoint unchanged and working
- [ ] Build: 0 errors
